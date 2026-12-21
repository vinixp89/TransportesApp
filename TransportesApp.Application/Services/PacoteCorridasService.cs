using TransportesApp.Application.DTOs;
using TransportesApp.Domain.Entities;
using TransportesApp.Domain.Enums;
using TransportesApp.Domain.Interfaces;
using TransportesApp.Domain.ValueObjects;

namespace TransportesApp.Application.Services
{
    public class PacoteCorridasService
    {
        private readonly IPacoteCorridasRepository _pacoteCorridasRepository;
        private readonly IAssinaturaPlanoRepository _assinaturaPlanoRepository;
        private readonly PagamentoService _pagamentoService;

        public PacoteCorridasService(
            IPacoteCorridasRepository pacoteCorridasRepository,
            IAssinaturaPlanoRepository assinaturaPlanoRepository,
            PagamentoService pagamentoService)
        {
            _pacoteCorridasRepository = pacoteCorridasRepository;
            _assinaturaPlanoRepository = assinaturaPlanoRepository;
            _pagamentoService = pagamentoService;
        }

        // Não depende do repositório — é só a tabela de preços do domínio, montada pra exibição.
        // Moto só tem catálogo da categoria Normal e só das faixas que atende (até 40km) — Executivo é
        // só de carro.
        public IEnumerable<CatalogoPacoteResponse> ObterCatalogo(
            CategoriaCorrida categoria = CategoriaCorrida.Normal, TipoVeiculo tipoVeiculo = TipoVeiculo.Carro)
        {
            if (tipoVeiculo == TipoVeiculo.Moto && categoria == CategoriaCorrida.Executivo)
                return Enumerable.Empty<CatalogoPacoteResponse>();

            return FaixaDistancia.ListarTodas()
                .Where(faixa => tipoVeiculo == TipoVeiculo.Carro || faixa.AtendeMoto)
                .Select(faixa => new CatalogoPacoteResponse(
                    faixa.Cor,
                    categoria,
                    faixa.ObterPreco(categoria, tipoVeiculo),
                    FaixaDistancia.TamanhosPacoteDisponiveis
                        .Select(quantidade => new TamanhoPacoteResponse(quantidade, faixa.ObterPrecoPacote(quantidade, categoria, tipoVeiculo)))
                        .ToList(),
                    tipoVeiculo
                ));
        }

        // Cria o pacote (ainda Pago=false) e abre o checkout do Mercado Pago (cartão/boleto) pelo
        // valor exato — o pacote só fica utilizável de verdade quando o pagamento confirmar (ver
        // PagamentoService.AplicarEfeitoColateralAsync).
        public async Task<IniciarCompraPacoteResponse> IniciarCompraAsync(CriarPacoteCorridasRequest request, Guid clienteId, string emailCliente)
        {
            var pacote = await CriarPendentePagamentoAsync(request, clienteId);

            var descricao = $"Pacote de {pacote.QuantidadeTotal} corridas — faixa {pacote.Faixa}{(pacote.TipoVeiculo == TipoVeiculo.Moto ? " (moto)" : "")}";
            var pagamento = await _pagamentoService.IniciarPagamentoAsync(
                clienteId, TipoReferenciaPagamento.PacoteCorridas, pacote.Id, pacote.PrecoPago, descricao, emailCliente);

            return new IniciarCompraPacoteResponse(pacote.Id, pagamento.CheckoutUrl);
        }

        // Mesma ideia do IniciarCompraAsync, só que pagando via Pix direto (QR Code na hora).
        public async Task<IniciarCompraPacotePixResponse> IniciarCompraPixAsync(CriarPacoteCorridasRequest request, Guid clienteId, string emailCliente, string cpfCliente)
        {
            var pacote = await CriarPendentePagamentoAsync(request, clienteId);

            var descricao = $"Pacote de {pacote.QuantidadeTotal} corridas — faixa {pacote.Faixa}{(pacote.TipoVeiculo == TipoVeiculo.Moto ? " (moto)" : "")}";
            var pix = await _pagamentoService.IniciarPagamentoPixAsync(
                clienteId, TipoReferenciaPagamento.PacoteCorridas, pacote.Id, pacote.PrecoPago, descricao, emailCliente, cpfCliente);

            return new IniciarCompraPacotePixResponse(pacote.Id, pix.PagamentoGatewayId, pix.QrCodeCopiaCola, pix.QrCodeBase64);
        }

        private async Task<PacoteCorridas> CriarPendentePagamentoAsync(CriarPacoteCorridasRequest request, Guid clienteId)
        {
            if (request.TipoVeiculo == TipoVeiculo.Moto && !FaixaDistancia.ObterPorCor(request.Faixa).AtendeMoto)
                throw new ArgumentException($"A faixa {request.Faixa} não é atendida por moto (limite de {FaixaDistancia.DistanciaMaximaMotoKm:0}km).");

            var percentualDesconto = await ObterPercentualDescontoAsync(clienteId);
            var usadasNoMes = percentualDesconto > 0 ? await ContarCorridasComDescontoNoMesAsync(clienteId) : 0;
            var restantes = Math.Max(0, PlanoAssinatura.LimiteCorridasComDescontoPorMes - usadasNoMes);

            var pacote = new PacoteCorridas(
                clienteId, request.Faixa, request.Quantidade, percentualDesconto, categoria: request.Categoria,
                tipoVeiculo: request.TipoVeiculo, unidadesComDescontoDisponiveis: restantes);

            await _pacoteCorridasRepository.AdicionarAsync(pacote);

            return pacote;
        }

        // Desconto do plano de assinatura ativo do cliente, se tiver (ver PlanoAssinatura.PercentualDescontoPacotes).
        // 0 pra quem não tem assinatura ativa ou cujo plano não dá desconto (ex: Básico).
        private async Task<decimal> ObterPercentualDescontoAsync(Guid clienteId)
        {
            var assinatura = await _assinaturaPlanoRepository.ObterAtivaPorClienteAsync(clienteId);

            if (assinatura is null)
                return 0m;

            return PlanoAssinatura.ObterPorTipo(assinatura.Tipo).PercentualDescontoPacotes;
        }

        // Corridas de pacote já compradas com desconto neste mês (mês civil, horário de Brasília) —
        // pacotes pagos, mais os ainda pendentes criados há pouco, pra ninguém abrir vários checkouts
        // de uma vez e estourar o teto antes de pagar o primeiro.
        private async Task<int> ContarCorridasComDescontoNoMesAsync(Guid clienteId)
        {
            var agoraBrasilia = DateTime.UtcNow.AddHours(-3);
            var inicioDoMesUtc = new DateTime(agoraBrasilia.Year, agoraBrasilia.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(3);
            var limitePendentes = DateTime.UtcNow.AddMinutes(-30);

            var pacotes = await _pacoteCorridasRepository.ListarPorClienteAsync(clienteId);

            return pacotes
                .Where(p => p.DataCompra >= inicioDoMesUtc && (p.Pago || p.DataCompra >= limitePendentes))
                .Sum(p => p.QuantidadeComDesconto);
        }

        public async Task<DescontoMensalPacotesResponse> ObterDescontoMensalAsync(Guid clienteId)
        {
            var percentual = await ObterPercentualDescontoAsync(clienteId);
            var limite = PlanoAssinatura.LimiteCorridasComDescontoPorMes;

            if (percentual <= 0)
                return new DescontoMensalPacotesResponse(0m, limite, 0, 0);

            var usadas = await ContarCorridasComDescontoNoMesAsync(clienteId);
            return new DescontoMensalPacotesResponse(percentual, limite, Math.Min(usadas, limite), Math.Max(0, limite - usadas));
        }

        public async Task<PacoteCorridasResponse?> ObterPorIdAsync(Guid id)
        {
            var pacote = await _pacoteCorridasRepository.ObterPorIdAsync(id);

            return pacote is null ? null : MapearParaResponse(pacote);
        }

        public async Task<IEnumerable<PacoteCorridasResponse>> ListarPorClienteAsync(Guid clienteId)
        {
            var pacotes = await _pacoteCorridasRepository.ListarPorClienteAsync(clienteId);

            // Pacote com Pago=false ainda está esperando confirmação do Mercado Pago — não existe
            // pro cliente até lá (ver PacoteCorridas.TemCorridaDisponivel).
            return pacotes.Where(p => p.Pago).Select(MapearParaResponse);
        }

        private static PacoteCorridasResponse MapearParaResponse(PacoteCorridas pacote)
        {
            return new PacoteCorridasResponse(
                pacote.Id,
                pacote.ClienteId,
                pacote.Faixa,
                pacote.Categoria,
                pacote.QuantidadeTotal,
                pacote.QuantidadeUsada,
                pacote.QuantidadeRestante,
                pacote.PrecoPago,
                pacote.DataCompra,
                pacote.TipoVeiculo
            );
        }
    }
}
