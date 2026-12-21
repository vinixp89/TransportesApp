using Microsoft.Extensions.Logging;
using TransportesApp.Application.DTOs;
using TransportesApp.Domain.Entities;
using TransportesApp.Domain.Enums;
using TransportesApp.Domain.Interfaces;
using TransportesApp.Domain.ValueObjects;

namespace TransportesApp.Application.Services
{
    public class CorridaService
    {
        private readonly ICorridaRepository _corridaRepository;
        private readonly IMapsService _mapsService;
        private readonly IPacoteCorridasRepository _pacoteCorridasRepository;
        private readonly IMotoristaRepository _motoristaRepository;
        private readonly IClienteRepository _clienteRepository;
        private readonly IAssinaturaPlanoRepository _assinaturaPlanoRepository;
        private readonly AssinaturaMotoristaExecutivoService _assinaturaMotoristaExecutivoService;
        private readonly CarteiraMotoristaService _carteiraMotoristaService;
        private readonly BonusMotoristaService _bonusMotoristaService;
        private readonly PagamentoService _pagamentoService;
        private readonly ILogger<CorridaService> _logger;

        public CorridaService(
            ICorridaRepository corridaRepository,
            IMapsService mapsService,
            IPacoteCorridasRepository pacoteCorridasRepository,
            IMotoristaRepository motoristaRepository,
            IClienteRepository clienteRepository,
            IAssinaturaPlanoRepository assinaturaPlanoRepository,
            AssinaturaMotoristaExecutivoService assinaturaMotoristaExecutivoService,
            CarteiraMotoristaService carteiraMotoristaService,
            BonusMotoristaService bonusMotoristaService,
            PagamentoService pagamentoService,
            ILogger<CorridaService> logger)
        {
            _corridaRepository = corridaRepository;
            _mapsService = mapsService;
            _pacoteCorridasRepository = pacoteCorridasRepository;
            _motoristaRepository = motoristaRepository;
            _clienteRepository = clienteRepository;
            _assinaturaPlanoRepository = assinaturaPlanoRepository;
            _assinaturaMotoristaExecutivoService = assinaturaMotoristaExecutivoService;
            _carteiraMotoristaService = carteiraMotoristaService;
            _bonusMotoristaService = bonusMotoristaService;
            _pagamentoService = pagamentoService;
            _logger = logger;
        }

        public async Task<CorridaResponse> CriarAsync(CriarCorridasRequest request, Guid clienteId)
        {
            // Corrida avulsa não passa mais por aqui — precisa de pagamento via Mercado Pago antes de
            // existir de verdade (ver IniciarCorridaAvulsaAsync, desde que a carteira digital saiu do
            // app Cliente). Pacote e BeneficioPlano continuam instantâneos, já foram pagos/liberados antes.
            if (request.TipoConsumo == TipoConsumo.Avulsa)
                throw new InvalidOperationException("Corrida avulsa precisa ser iniciada via /Corridas/avulsa (fluxo de pagamento).");

            // Benefício de corrida grátis do plano continua exclusivo da categoria Normal — pacote
            // Executivo já é permitido desde o #27 (ver ValidarPacoteAsync, que confere se o pacote é
            // da mesma categoria da corrida pedida).
            if (request.Categoria == CategoriaCorrida.Executivo && request.TipoConsumo == TipoConsumo.BeneficioPlano)
                throw new InvalidOperationException("A categoria Executivo não está disponível para o benefício de corrida grátis do plano.");

            ValidarTipoVeiculo(request);

            // Moto não tem corrida grátis do plano (decisão de produto) — só carro Normal.
            if (request.TipoVeiculo == TipoVeiculo.Moto && request.TipoConsumo == TipoConsumo.BeneficioPlano)
                throw new InvalidOperationException("O benefício de corrida grátis do plano não vale para corridas de moto.");

            var rota = await CalcularRotaAsync(request.Origem, request.Destino, request.TipoVeiculo);

            // Se a corrida é por pacote, valida que o pacote existe, é do cliente, é da faixa certa
            // e ainda tem corridas disponíveis — só depois disso ele é efetivamente consumido.
            var pacote = await ValidarPacoteAsync(request, clienteId, rota.Faixa);

            // Assinatura ativa do cliente (se tiver) — usada tanto pra validar/consumir o benefício de
            // corrida grátis (TipoConsumo.BeneficioPlano) quanto pra registrar que uma corrida paga foi
            // feita no mês (o que libera esse benefício pra próxima vez). Busca uma vez só e reaproveita.
            var assinatura = await _assinaturaPlanoRepository.ObterAtivaPorClienteAsync(clienteId);

            if (request.TipoConsumo == TipoConsumo.BeneficioPlano)
                ValidarBeneficioPlano(assinatura, rota.Faixa);

            var corrida = new Corrida(
                clienteId: clienteId,
                origem: rota.Origem,
                destino: rota.Destino,
                distanciaEstimadaKm: rota.DistanciaKm,
                faixa: rota.Faixa,
                tipoConsumo: request.TipoConsumo,
                pacoteCorridasId: request.PacoteCorridasId,
                categoria: request.Categoria,
                tipoVeiculo: request.TipoVeiculo
            );

            await _corridaRepository.AdicionarAsync(corrida);

            if (pacote is not null)
            {
                pacote.UsarCorrida();
                await _pacoteCorridasRepository.AtualizarAsync(pacote);
            }

            if (assinatura is not null)
            {
                var agora = DateTime.UtcNow;

                // Corrida grátis consome o benefício; corrida por pacote conta como "corrida paga" e
                // libera o benefício pro resto do mês (ver AssinaturaPlano). Avulsa registra isso em
                // PagamentoService, só quando o pagamento é confirmado — não aqui.
                if (request.TipoConsumo == TipoConsumo.BeneficioPlano)
                    assinatura.UsarBeneficioGratis(agora);
                else
                    assinatura.RegistrarCorridaPaga(agora);

                await _assinaturaPlanoRepository.AtualizarAsync(assinatura);
            }

            return MapearParaResponse(corrida, rota.Avisos.Count > 0 ? rota.Avisos : null);
        }

        // Corrida avulsa: calcula a rota/preço, cria a corrida já (em AguardandoPagamento — ver
        // Corrida.ctor) e abre um pagamento no Mercado Pago pelo valor exato dela. Diferente do fluxo
        // antigo (debitar carteira na hora), aqui a corrida só fica visível pros motoristas depois que
        // o pagamento for aprovado (ver PagamentoService.AplicarEfeitoColateralAsync, caso
        // TipoReferenciaPagamento.Corrida).
        public async Task<IniciarCorridaAvulsaResponse> IniciarCorridaAvulsaAsync(CriarCorridasRequest request, Guid clienteId, string emailCliente)
        {
            ValidarTipoVeiculo(request);

            var rota = await CalcularRotaAsync(request.Origem, request.Destino, request.TipoVeiculo);
            var preco = rota.Faixa.ObterPreco(request.Categoria, request.TipoVeiculo);

            var corrida = new Corrida(
                clienteId: clienteId,
                origem: rota.Origem,
                destino: rota.Destino,
                distanciaEstimadaKm: rota.DistanciaKm,
                faixa: rota.Faixa,
                tipoConsumo: TipoConsumo.Avulsa,
                pacoteCorridasId: null,
                categoria: request.Categoria,
                tipoVeiculo: request.TipoVeiculo
            );

            await _corridaRepository.AdicionarAsync(corrida);

            var descricao = $"Corrida avulsa — faixa {rota.Faixa.Cor} ({(request.TipoVeiculo == TipoVeiculo.Moto ? "moto" : request.Categoria.ToString())})";
            var pagamento = await _pagamentoService.IniciarPagamentoAsync(
                clienteId, TipoReferenciaPagamento.Corrida, corrida.Id, preco, descricao, emailCliente);

            return new IniciarCorridaAvulsaResponse(corrida.Id, pagamento.CheckoutUrl);
        }

        // Mesma ideia do IniciarCorridaAvulsaAsync acima, só que pagando via Pix direto (Checkout API,
        // sem redirecionar pro Mercado Pago) — ver PagamentoService.IniciarPagamentoPixAsync. cpfCliente
        // é exigido pelo Mercado Pago pra criar um pagamento Pix (identification.number).
        public async Task<IniciarCorridaAvulsaPixResponse> IniciarCorridaAvulsaPixAsync(
            CriarCorridasRequest request, Guid clienteId, string emailCliente, string cpfCliente)
        {
            ValidarTipoVeiculo(request);

            var rota = await CalcularRotaAsync(request.Origem, request.Destino, request.TipoVeiculo);
            var preco = rota.Faixa.ObterPreco(request.Categoria, request.TipoVeiculo);

            var corrida = new Corrida(
                clienteId: clienteId,
                origem: rota.Origem,
                destino: rota.Destino,
                distanciaEstimadaKm: rota.DistanciaKm,
                faixa: rota.Faixa,
                tipoConsumo: TipoConsumo.Avulsa,
                pacoteCorridasId: null,
                categoria: request.Categoria,
                tipoVeiculo: request.TipoVeiculo
            );

            await _corridaRepository.AdicionarAsync(corrida);

            var descricao = $"Corrida avulsa — faixa {rota.Faixa.Cor} ({(request.TipoVeiculo == TipoVeiculo.Moto ? "moto" : request.Categoria.ToString())})";
            var pix = await _pagamentoService.IniciarPagamentoPixAsync(
                clienteId, TipoReferenciaPagamento.Corrida, corrida.Id, preco, descricao, emailCliente, cpfCliente);

            return new IniciarCorridaAvulsaPixResponse(corrida.Id, pix.PagamentoGatewayId, pix.QrCodeCopiaCola, pix.QrCodeBase64);
        }

        // ---- Entregas e mudanças -------------------------------------------------------------------
        // Mesmo fluxo da corrida avulsa (pagamento antes de aparecer pros motoristas), com preço da
        // TabelaEntrega e a carga descrita pelo cliente. Só pagamento avulso: sem pacote nem benefício
        // de plano. Corrida.CriarEntrega lança ArgumentException (descrição vazia/grande) — vira
        // InvalidOperationException aqui pra o controller responder 400 igual aos outros erros.
        public async Task<EstimarEntregaResponse> EstimarEntregaAsync(EstimarEntregaRequest request)
        {
            var rota = await CalcularRotaAsync(request.Origem, request.Destino);

            var precos = TabelaEntrega.ListarVeiculos()
                .Select(v =>
                {
                    var valorBase = TabelaEntrega.ObterPreco(v, rota.Faixa.Cor);
                    var total = TabelaEntrega.ObterPreco(v, rota.Faixa.Cor, request.PrecisaAjudante);
                    return new PrecoEntregaResponse(v, TabelaEntrega.ObterNome(v), total, valorBase, total - valorBase);
                })
                .ToList();

            return new EstimarEntregaResponse(
                MapearEnderecoResponse(rota.Origem),
                MapearEnderecoResponse(rota.Destino),
                rota.DistanciaKm,
                rota.DuracaoMinutos,
                rota.Faixa.Cor,
                precos,
                rota.Avisos.Count > 0 ? rota.Avisos : null);
        }

        private async Task<(Corrida Corrida, decimal Preco, string Descricao)> CriarEntregaAvulsaAsync(CriarEntregaRequest request, Guid clienteId)
        {
            var rota = await CalcularRotaAsync(request.Origem, request.Destino);
            var preco = TabelaEntrega.ObterPreco(request.Veiculo, rota.Faixa.Cor, request.PrecisaAjudante);

            Corrida corrida;
            try
            {
                corrida = Corrida.CriarEntrega(
                    clienteId, rota.Origem, rota.Destino, rota.DistanciaKm, rota.Faixa, request.Veiculo, request.DescricaoCarga,
                    request.QuantidadeCaixas, request.PesoEstimadoKg, request.PrecisaAjudante);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationException(ex.Message);
            }

            await _corridaRepository.AdicionarAsync(corrida);

            var descricao = $"Entrega ({TabelaEntrega.ObterNome(request.Veiculo)}{(request.PrecisaAjudante ? " com ajudante" : "")}) — faixa {rota.Faixa.Cor}";
            return (corrida, preco, descricao);
        }

        public async Task<IniciarCorridaAvulsaResponse> IniciarEntregaAsync(CriarEntregaRequest request, Guid clienteId, string emailCliente)
        {
            var (corrida, preco, descricao) = await CriarEntregaAvulsaAsync(request, clienteId);

            var pagamento = await _pagamentoService.IniciarPagamentoAsync(
                clienteId, TipoReferenciaPagamento.Corrida, corrida.Id, preco, descricao, emailCliente);

            return new IniciarCorridaAvulsaResponse(corrida.Id, pagamento.CheckoutUrl);
        }

        public async Task<IniciarCorridaAvulsaPixResponse> IniciarEntregaPixAsync(
            CriarEntregaRequest request, Guid clienteId, string emailCliente, string cpfCliente)
        {
            var (corrida, preco, descricao) = await CriarEntregaAvulsaAsync(request, clienteId);

            var pix = await _pagamentoService.IniciarPagamentoPixAsync(
                clienteId, TipoReferenciaPagamento.Corrida, corrida.Id, preco, descricao, emailCliente, cpfCliente);

            return new IniciarCorridaAvulsaPixResponse(corrida.Id, pix.PagamentoGatewayId, pix.QrCodeCopiaCola, pix.QrCodeBase64);
        }

        // Valida que o cliente pode mesmo usar a corrida grátis do plano: precisa ter assinatura ativa,
        // o plano precisa ter esse benefício, a corrida solicitada precisa ser exatamente da cor que o
        // plano libera de graça, e o benefício precisa estar disponível (já fez 1 corrida paga no mês e
        // ainda não usou a grátis). Lançado antes de criar a corrida, igual ValidarPacoteAsync faz.
        private static void ValidarBeneficioPlano(AssinaturaPlano? assinatura, FaixaDistancia faixa)
        {
            if (assinatura is null)
                throw new InvalidOperationException("Você não tem uma assinatura ativa com esse benefício.");

            var plano = PlanoAssinatura.ObterPorTipo(assinatura.Tipo);

            if (plano.CorGratisPorMes is null)
                throw new InvalidOperationException($"O plano {plano.Nome} não inclui corrida grátis mensal.");

            if (plano.CorGratisPorMes != faixa.Cor)
                throw new InvalidOperationException(
                    $"O benefício do seu plano vale só pra corridas da faixa {plano.CorGratisPorMes}, mas essa corrida caiu na faixa {faixa.Cor}.");

            var agora = DateTime.UtcNow;

            if (!assinatura.CorridaPagaLiberouBeneficioNoMes(agora))
                throw new InvalidOperationException("Faça uma corrida paga (avulsa ou por pacote) neste mês pra liberar sua corrida grátis.");

            if (assinatura.BeneficioJaUsadoNoMes(agora))
                throw new InvalidOperationException("Você já usou sua corrida grátis deste mês — ela não é acumulável.");
        }

        // Calcula rota/faixa/valor sem persistir nada — pra tela de confirmação mostrar preço e faixa
        // antes do cliente efetivamente solicitar a corrida.
        public async Task<EstimarCorridaResponse> EstimarAsync(EstimarCorridaRequest request)
        {
            var rota = await CalcularRotaAsync(request.Origem, request.Destino);

            return new EstimarCorridaResponse(
                MapearEnderecoResponse(rota.Origem),
                MapearEnderecoResponse(rota.Destino),
                rota.DistanciaKm,
                rota.DuracaoMinutos,
                rota.Faixa.Cor,
                rota.Faixa.ObterPreco(CategoriaCorrida.Normal),
                rota.Faixa.ObterPreco(CategoriaCorrida.Executivo),
                rota.Avisos.Count > 0 ? rota.Avisos : null,
                rota.DistanciaKm <= FaixaDistancia.DistanciaMaximaMotoKm ? rota.Faixa.PrecoAvulsoMoto : null
            );
        }

        // Geocodifica origem/destino, calcula distância+duração via API de mapas e classifica a faixa.
        // Usado tanto por CriarAsync (que persiste) quanto por EstimarAsync (que só devolve o cálculo).
        // tipoVeiculo Moto recusa distâncias acima de 40km (ver FaixaDistancia.ClassificarPorDistancia) —
        // a estimativa usa o default (Carro) justamente pra poder mostrar o preço de carro mesmo quando
        // a moto não atende aquela distância.
        private async Task<RotaCalculada> CalcularRotaAsync(
            EnderecoRequest origemRequest, EnderecoRequest destinoRequest, TipoVeiculo tipoVeiculo = TipoVeiculo.Carro)
        {
            var avisos = new List<string>();

            var (origem, origemParcial) = await ResolverEnderecoAsync(origemRequest);
            if (origemParcial)
                avisos.Add("O endereço de origem foi localizado com correspondência parcial pelo Google Maps — confira se está correto.");

            var (destino, destinoParcial) = await ResolverEnderecoAsync(destinoRequest);
            if (destinoParcial)
                avisos.Add("O endereço de destino foi localizado com correspondência parcial pelo Google Maps — confira se está correto.");

            var (distanciaKm, duracaoMinutos) = await _mapsService.CalcularRotaAsync(
                origem.Latitude, origem.Longitude, destino.Latitude, destino.Longitude);

            var faixa = FaixaDistancia.ClassificarPorDistancia(distanciaKm, tipoVeiculo);

            return new RotaCalculada(origem, destino, distanciaKm, duracaoMinutos, faixa, avisos);
        }

        private sealed record RotaCalculada(
            Endereco Origem,
            Endereco Destino,
            double DistanciaKm,
            double? DuracaoMinutos,
            FaixaDistancia Faixa,
            List<string> Avisos
        );

        // Não consome o pacote aqui — só valida e devolve, pra só debitar depois que a corrida
        // já tiver sido persistida com sucesso (evita descontar corrida do pacote e a criação falhar depois).
        private async Task<PacoteCorridas?> ValidarPacoteAsync(CriarCorridasRequest request, Guid clienteId, FaixaDistancia faixa)
        {
            if (request.TipoConsumo != TipoConsumo.Pacote)
                return null;

            if (request.PacoteCorridasId is null)
                throw new InvalidOperationException("Informe o pacoteCorridasId para corridas com tipoConsumo Pacote.");

            var pacote = await _pacoteCorridasRepository.ObterPorIdAsync(request.PacoteCorridasId.Value);

            if (pacote is null)
                throw new InvalidOperationException("Pacote de corridas não encontrado.");

            if (pacote.ClienteId != clienteId)
                throw new InvalidOperationException("Este pacote de corridas não pertence a você.");

            if (pacote.Faixa != faixa.Cor)
                throw new InvalidOperationException(
                    $"Este pacote é da faixa {pacote.Faixa}, mas a corrida solicitada caiu na faixa {faixa.Cor}. " +
                    "Use um pacote da faixa correta ou solicite como corrida avulsa.");

            if (pacote.Categoria != request.Categoria)
                throw new InvalidOperationException(
                    $"Este pacote é da categoria {pacote.Categoria}, mas a corrida solicitada é {request.Categoria}. " +
                    "Use um pacote da categoria correta ou solicite como corrida avulsa.");

            if (pacote.TipoVeiculo != request.TipoVeiculo)
                throw new InvalidOperationException(
                    $"Este pacote é de {DescreverVeiculo(pacote.TipoVeiculo)}, mas a corrida solicitada é de {DescreverVeiculo(request.TipoVeiculo)}. " +
                    "Use um pacote do mesmo tipo de veículo ou solicite como corrida avulsa.");

            if (!pacote.TemCorridaDisponivel)
                throw new InvalidOperationException("Este pacote não tem corridas disponíveis. Compre um novo pacote ou solicite como corrida avulsa.");

            return pacote;
        }

        private static string DescreverVeiculo(TipoVeiculo tipo) => tipo == TipoVeiculo.Moto ? "moto" : "carro";

        // Moto é só da categoria Normal (Executivo é exclusivo de carro).
        private static void ValidarTipoVeiculo(CriarCorridasRequest request)
        {
            if (request.TipoVeiculo == TipoVeiculo.Moto && request.Categoria == CategoriaCorrida.Executivo)
                throw new InvalidOperationException("A categoria Executivo é só para carro.");
        }

        public async Task<CorridaResponse?> ObterPorIdAsync(Guid id)
        {
            var corrida = await _corridaRepository.ObterPorIdAsync(id);

            return corrida is null ? null : MapearParaResponse(corrida);
        }

        public async Task<IEnumerable<CorridaResponse>> ListarAsync()
        {
            var corridas = await _corridaRepository.ListarAsync();

            return corridas.Select(c => MapearParaResponse(c));
        }

        // Histórico completo pro painel de Admin — todas as corridas do sistema, mais recentes
        // primeiro, já com nome/e-mail do cliente e placa/modelo do motorista resolvidos (em vez
        // dos IDs crus que o CorridaResponse normal expõe).
        public async Task<IEnumerable<CorridaAdminResponse>> ListarParaAdminAsync()
        {
            var corridas = (await _corridaRepository.ListarAsync())
                .OrderByDescending(c => c.DataSolicitacao)
                .ToList();

            var clientes = (await _clienteRepository.ListarAsync()).ToDictionary(c => c.Id);
            var motoristas = (await _motoristaRepository.ListarAsync()).ToDictionary(m => m.Id);

            return corridas.Select(corrida =>
            {
                var response = MapearParaResponse(corrida);
                clientes.TryGetValue(corrida.ClienteId, out var cliente);
                Motorista? motorista = null;
                if (corrida.MotoristaId is Guid motoristaId)
                    motoristas.TryGetValue(motoristaId, out motorista);

                return new CorridaAdminResponse(
                    response.Id,
                    cliente?.Nome ?? "(cliente não encontrado)",
                    cliente?.Email ?? "-",
                    motorista?.PlacaVeiculo,
                    motorista?.ModeloVeiculo,
                    response.Origem,
                    response.Destino,
                    response.DistanciaEstimadaKm,
                    response.DistanciaRealKm,
                    response.FaixaContratada,
                    response.Categoria,
                    response.ValorReferencia,
                    response.ValorMotorista,
                    response.TipoConsumo,
                    response.Status,
                    response.DataSolicitacao,
                    response.TipoVeiculo,
                    response.TipoServico,
                    response.VeiculoEntrega
                );
            });
        }

        // Extrato de corridas do próprio motorista (mais recentes primeiro, ver CorridaRepository).
        public async Task<IEnumerable<CorridaResponse>> ListarPorMotoristaAsync(Guid motoristaId)
        {
            var corridas = await _corridaRepository.ListarPorMotoristaIdAsync(motoristaId);

            return corridas.Select(c => MapearParaResponse(c));
        }

        // Histórico de corridas do próprio cliente (mais recentes primeiro).
        public async Task<IEnumerable<CorridaResponse>> ListarPorClienteAsync(Guid clienteId)
        {
            var corridas = await _corridaRepository.ListarPorClienteIdAsync(clienteId);

            return corridas.Select(c => MapearParaResponse(c));
        }

        // Corrida em andamento do próprio cliente (qualquer status que não seja final) — pro app
        // mostrar um banner "corrida em andamento" e levar direto de volta pro acompanhamento, em
        // vez do cliente precisar lembrar que pediu uma corrida. No máximo uma por vez.
        public async Task<CorridaResponse?> ObterAtualDoClienteAsync(Guid clienteId)
        {
            var corridas = await _corridaRepository.ListarPorClienteIdAsync(clienteId);

            var atual = corridas.FirstOrDefault(c =>
                c.Status is StatusCorrida.Solicitada or StatusCorrida.Confirmada or StatusCorrida.EmAndamento);

            return atual is null ? null : MapearParaResponse(atual);
        }

        // Corridas aguardando motorista (Solicitada, sem ninguém atribuído ainda) — pro motorista
        // ver o que tem disponível pra aceitar. Mais recentes primeiro.
        // motoristaId decide se corridas Executivo entram na lista — motorista sem assinatura Executivo ativa
        // e veículo elegível nem vê essas corridas (ver AssinaturaMotoristaExecutivoService.EstaElegivelAsync).
        public async Task<IEnumerable<CorridaResponse>> ListarPendentesAsync(Guid motoristaId)
        {
            var corridas = await _corridaRepository.ListarAsync();
            var elegivelParaExecutivo = await _assinaturaMotoristaExecutivoService.EstaElegivelAsync(motoristaId);
            var motorista = await _motoristaRepository.ObterPorIdAsync(motoristaId);

            // Motorista de moto só vê corrida de moto e o de carro só de carro — motorista não
            // encontrado cai em Carro (mesmo default de quem se cadastrou antes da moto existir).
            var tipoVeiculoMotorista = motorista?.TipoVeiculo ?? TipoVeiculo.Carro;

            if (motorista is null)
                return Enumerable.Empty<CorridaResponse>();

            // Sem as 3 fotos de verificação (selfie, veículo e placa) o motorista não vê corrida
            // nenhuma — ver AtribuirMotoristaAsync, que recusa na hora de aceitar. Recusa com mensagem
            // (em vez de devolver a lista vazia) porque o app antigo mostra a mensagem de erro do
            // servidor na Home, e assim o motorista entende o motivo mesmo sem a tela de envio de fotos,
            // que só existe nas versões novas do app.
            if (!motorista.FotosBasicasEnviadas)
                throw new InvalidOperationException(
                    "Pra receber corridas, envie suas fotos de verificação (selfie, veículo e placa). " +
                    "Atualize o app Vai na Boa Motorista na Play Store: a versão nova tem a tela de envio das fotos.");

            return corridas
                .Where(c => c.Status == StatusCorrida.Solicitada)
                .Where(c => c.TipoServico == TipoServico.Entrega
                    // Entrega: só motorista que faz entregas e com exatamente o veículo pedido — quem só
                    // faz transporte de pessoas nem vê a chamada.
                    ? motorista.AtendeEntregas && motorista.VeiculoEntrega == c.VeiculoEntrega
                    // Corrida de passageiro: quem só faz entregas não vê, e o tipo de veículo e o
                    // Executivo seguem as regras de antes.
                    : motorista.AtendeCorridas
                        && c.TipoVeiculo == tipoVeiculoMotorista
                        && (c.Categoria != CategoriaCorrida.Executivo || elegivelParaExecutivo))
                .OrderByDescending(c => c.DataSolicitacao)
                .Select(c => MapearParaResponse(c));
        }

        // Corrida que o motorista aceitou e ainda não finalizou (Confirmada ou EmAndamento) — no
        // máximo uma por vez, já que aceitar uma corrida deixa o motorista EmCorrida (ver
        // AtribuirMotoristaAsync), o que bloqueia aceitar outra até finalizar/cancelar essa.
        public async Task<CorridaResponse?> ObterAtualDoMotoristaAsync(Guid motoristaId)
        {
            var corridas = await _corridaRepository.ListarPorMotoristaIdAsync(motoristaId);

            var atual = corridas.FirstOrDefault(c => c.Status is StatusCorrida.Confirmada or StatusCorrida.EmAndamento);

            return atual is null ? null : MapearParaResponse(atual);
        }

        public async Task<CorridaResponse?> AtribuirMotoristaAsync(Guid corridaId, Guid motoristaId)
        {
            var corrida = await _corridaRepository.ObterPorIdAsync(corridaId);

            if (corrida is null)
                return null;

            var motorista = await _motoristaRepository.ObterPorIdAsync(motoristaId);

            if (motorista is null)
                throw new InvalidOperationException("Motorista não encontrado.");

            if (!motorista.FotosBasicasEnviadas)
                throw new InvalidOperationException(
                    "Pra aceitar corridas você precisa enviar as fotos de verificação (selfie, veículo e placa). " +
                    "Abra o app, complete o cadastro e atualize o app se não aparecer a tela de envio.");

            if (corrida.TipoServico == TipoServico.Entrega)
            {
                if (!motorista.AtendeEntregas || motorista.VeiculoEntrega != corrida.VeiculoEntrega)
                    throw new InvalidOperationException(
                        $"Essa é uma entrega de {TabelaEntrega.ObterNome(corrida.VeiculoEntrega ?? CategoriaEntrega.CarroPequeno).ToLowerInvariant()} — só motoristas de entregas com esse veículo podem aceitar.");
            }
            else
            {
                if (!motorista.AtendeCorridas)
                    throw new InvalidOperationException("Você está cadastrado só pra entregas — essa é uma corrida de passageiro.");

                if (corrida.TipoVeiculo != motorista.TipoVeiculo)
                    throw new InvalidOperationException(corrida.TipoVeiculo == TipoVeiculo.Moto
                        ? "Essa corrida é de moto — só motoristas de moto podem aceitar."
                        : "Essa corrida é de carro — só motoristas de carro podem aceitar.");
            }

            if (corrida.Categoria == CategoriaCorrida.Executivo && !await _assinaturaMotoristaExecutivoService.EstaElegivelAsync(motoristaId))
                throw new InvalidOperationException("Essa corrida é da categoria Executivo — só motoristas com assinatura Executivo ativa e veículo elegível (até 3 anos) podem aceitar.");

            // Já valida internamente que o motorista está Disponivel antes de mudar pra EmCorrida.
            motorista.IniciarCorrida();

            corrida.AtribuirMotorista(motoristaId);

            await _corridaRepository.AtualizarAsync(corrida);
            await _motoristaRepository.AtualizarAsync(motorista);

            return MapearParaResponse(corrida);
        }

        public async Task<CorridaResponse?> IniciarViagemAsync(Guid corridaId, string codigoConfirmacao)
        {
            var corrida = await _corridaRepository.ObterPorIdAsync(corridaId);

            if (corrida is null)
                return null;

            corrida.IniciarViagem(codigoConfirmacao);

            await _corridaRepository.AtualizarAsync(corrida);

            return MapearParaResponse(corrida);
        }

        // Só o cliente dono da corrida vê esse código (ver CorridasController) — ele fala de viva
        // voz pro motorista, que precisa digitá-lo certo pra poder iniciar a viagem.
        public async Task<string?> ObterCodigoConfirmacaoAsync(Guid corridaId)
        {
            var corrida = await _corridaRepository.ObterPorIdAsync(corridaId);
            return corrida?.CodigoConfirmacao;
        }

        // Raio de tolerância pra considerar o motorista "no destino" — GPS de celular tem margem
        // de erro, então exigir posição exata travaria a finalização sem necessidade.
        private const double DistanciaMaximaParaFinalizarKm = 0.5;

        public async Task<FinalizarCorridaResponse?> FinalizarAsync(Guid corridaId, FinalizarCorridaRequest request)
        {
            var corrida = await _corridaRepository.ObterPorIdAsync(corridaId);

            if (corrida is null)
                return null;

            // Só dá pra finalizar perto do destino — evita finalizar (e cobrar) uma corrida que na
            // prática ainda não chegou. Exige que o motorista tenha localização atual conhecida.
            if (corrida.MotoristaId is not null)
            {
                var motoristaNaFinalizacao = await _motoristaRepository.ObterPorIdAsync(corrida.MotoristaId.Value);

                if (motoristaNaFinalizacao?.LatitudeAtual is null || motoristaNaFinalizacao.LongitudeAtual is null)
                    throw new InvalidOperationException("Não foi possível confirmar sua localização atual. Ative o GPS e tente de novo.");

                var distanciaAteDestino = CalcularDistanciaKm(
                    motoristaNaFinalizacao.LatitudeAtual.Value, motoristaNaFinalizacao.LongitudeAtual.Value,
                    corrida.Destino.Latitude, corrida.Destino.Longitude);

                if (distanciaAteDestino > DistanciaMaximaParaFinalizarKm)
                    throw new InvalidOperationException(
                        $"Você ainda está a {distanciaAteDestino:F1} km do destino — só dá pra finalizar a corrida perto de lá.");
            }

            var estourouFaixa = corrida.FinalizarCorrida(request.DistanciaReal);

            await _corridaRepository.AtualizarAsync(corrida);

            if (corrida.MotoristaId is not null)
            {
                var motorista = await _motoristaRepository.ObterPorIdAsync(corrida.MotoristaId.Value);

                if (motorista is not null)
                {
                    motorista.FinalizarCorrida();
                    await _motoristaRepository.AtualizarAsync(motorista);
                }

                // Repasse automático pro saldo do motorista — mesma regra usada em MapearParaResponse
                // (85% do valor de referência da faixa), independente de a corrida ter sido paga pelo
                // cliente, consumida de um pacote ou de uma corrida promocional/grátis: quem dirigiu
                // recebe normalmente, o custo de uma corrida grátis é da empresa, não do motorista.
                var valorReferenciaFinal = ObterValorReferencia(corrida);
                var valorMotoristaFinal = Math.Round(valorReferenciaFinal * (corrida.PercentualMotorista ?? PercentualMotorista), 2);
                await _carteiraMotoristaService.CreditarPorCorridaAsync(
                    corrida.MotoristaId.Value, valorMotoristaFinal,
                    $"{(corrida.TipoServico == TipoServico.Entrega ? "Entrega" : "Corrida")} finalizada ({corrida.FaixaContratada})");

                // Bônus de boas-vindas (ver BonusMotoristaService) — a corrida já foi finalizada e o
                // repasse creditado, então uma falha aqui só é logada, nunca desfaz nem trava a finalização.
                if (motorista is not null)
                {
                    try
                    {
                        await _bonusMotoristaService.LiberarAsync(motorista.Id);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Falha ao liberar bônus de boas-vindas do motorista {MotoristaId}", motorista.Id);
                    }
                }
            }

            return new FinalizarCorridaResponse(estourouFaixa, MapearParaResponse(corrida));
        }

        // sempreReembolsar vem do controller (ver CorridasController.Cancelar) e indica se quem está
        // cancelando NÃO é o cliente dono da corrida (motorista atribuído ou Admin) — nesse caso o
        // cancelamento sempre reverte o que já foi consumido, já que não foi o cliente quem desistiu.
        public async Task<CorridaResponse?> CancelarAsync(Guid corridaId, bool sempreReembolsar)
        {
            var corrida = await _corridaRepository.ObterPorIdAsync(corridaId);

            if (corrida is null)
                return null;

            var deveReverterConsumo = corrida.Cancelar(sempreReembolsar);

            await _corridaRepository.AtualizarAsync(corrida);

            if (deveReverterConsumo)
                await ReverterConsumoAsync(corrida);

            // Se já tinha motorista atribuído (e ele estava em corrida por causa dela), libera de volta.
            if (corrida.MotoristaId is not null)
            {
                var motorista = await _motoristaRepository.ObterPorIdAsync(corrida.MotoristaId.Value);

                if (motorista is not null && motorista.Status == StatusMotorista.EmCorrida)
                {
                    motorista.FinalizarCorrida();
                    await _motoristaRepository.AtualizarAsync(motorista);
                }
            }

            return MapearParaResponse(corrida);
        }

        // Desfaz o que foi consumido/debitado na criação da corrida (ver CriarAsync) — só chamado quando
        // Corrida.Cancelar() sinaliza que o cancelamento dá direito a reversão. Cada TipoConsumo sabe
        // devolver o que é seu; o valor usado pro estorno da carteira é o preço ATUAL da faixa (mesma
        // lógica de MapearParaResponse.valorReferencia) — como a tabela de preços é fixa em código
        // (ver FaixaDistancia), na prática é sempre o mesmo valor que foi debitado na criação.
        private async Task ReverterConsumoAsync(Corrida corrida)
        {
            switch (corrida.TipoConsumo)
            {
                case TipoConsumo.Pacote when corrida.PacoteCorridasId is not null:
                    var pacote = await _pacoteCorridasRepository.ObterPorIdAsync(corrida.PacoteCorridasId.Value);
                    // Pacote promocional (brinde da promoção de lançamento) nunca devolve a corrida —
                    // senão o cliente poderia cancelar e recriar a corrida de graça indefinidamente,
                    // efetivamente "sacando" o valor do brinde em corridas repetidas.
                    if (pacote is not null && !pacote.EhPromocional)
                    {
                        pacote.DevolverCorrida();
                        await _pacoteCorridasRepository.AtualizarAsync(pacote);
                    }
                    break;

                // Avulsa foi paga de verdade no Mercado Pago (não um saldo interno nosso) — cancelar
                // estorna o pagamento aprovado pra essa corrida. Não trava o cancelamento em si se o
                // estorno falhar (ex: prazo de estorno do Pix já passou) — a corrida cancela de
                // qualquer forma, só fica sem o dinheiro devolvido automaticamente nesse caso raro.
                case TipoConsumo.Avulsa:
                    try
                    {
                        await _pagamentoService.EstornarPorReferenciaAsync(TipoReferenciaPagamento.Corrida, corrida.Id);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Falha ao estornar pagamento da corrida {CorridaId} cancelada", corrida.Id);
                    }
                    break;

                case TipoConsumo.BeneficioPlano:
                    var assinatura = await _assinaturaPlanoRepository.ObterAtivaPorClienteAsync(corrida.ClienteId);
                    if (assinatura is not null)
                    {
                        assinatura.DevolverBeneficioGratis(DateTime.UtcNow);
                        await _assinaturaPlanoRepository.AtualizarAsync(assinatura);
                    }
                    break;
            }
        }

        // Sempre geocodifica o endereço em texto via Google Maps — o cliente não informa lat/long.
        // Devolve também se a correspondência foi parcial, pra sinalizar um possível endereço errado.
        private async Task<(Endereco Endereco, bool CorrespondenciaParcial)> ResolverEnderecoAsync(EnderecoRequest request)
        {
            var enderecoTexto = FormatarEnderecoParaGeocodificacao(request);
            var (latitude, longitude, correspondenciaParcial) = await _mapsService.GeocodificarAsync(enderecoTexto);

            var endereco = new Endereco(
                logradouro: request.Logradouro,
                numero: request.Numero,
                bairro: request.Bairro,
                cidade: request.Cidade,
                estado: request.Estado,
                latitude: latitude,
                longitude: longitude,
                complemento: request.Complemento
            );

            return (endereco, correspondenciaParcial);
        }

        private static string FormatarEnderecoParaGeocodificacao(EnderecoRequest request)
            => $"{request.Logradouro}, {request.Numero}, {request.Bairro}, {request.Cidade}, {request.Estado}, Brasil";

        private static EnderecoResponse MapearEnderecoResponse(Endereco endereco)
        {
            return new EnderecoResponse(
                endereco.Logradouro,
                endereco.Numero,
                endereco.Bairro,
                endereco.Cidade,
                endereco.Estado,
                endereco.Latitude,
                endereco.Longitude,
                endereco.Complemento
            );
        }

        // Percentual da corrida que fica com o motorista — o resto é a comissão da plataforma.
        // Fixo por enquanto (mesmo valor pra todo mundo); se um dia precisar variar por motorista
        // ou por período, é aqui que essa regra passa a olhar pra algum dado em vez de uma constante.
        public const decimal PercentualMotorista = 0.85m;

        // Preço de tabela da corrida: tabela de entregas (por classe de veículo) ou a de passageiros
        // (por categoria e tipo de veículo) — derivado na hora, nunca gravado.
        private static decimal ObterValorReferencia(Corrida corrida)
        {
            if (corrida.TipoServico == TipoServico.Entrega && corrida.VeiculoEntrega is not null)
                return TabelaEntrega.ObterPreco(corrida.VeiculoEntrega.Value, corrida.FaixaContratada, corrida.PrecisaAjudante);

            return FaixaDistancia.ObterPorCor(corrida.FaixaContratada).ObterPreco(corrida.Categoria, corrida.TipoVeiculo);
        }

        private static CorridaResponse MapearParaResponse(Corrida corrida, IReadOnlyList<string>? avisosEndereco = null)
        {
            // ValorReferencia não é gravado na corrida — é derivado da faixa contratada (e da categoria)
            // na hora de responder, pra sempre refletir a tabela de preços atual em vez de um valor que
            // poderia ficar desatualizado.
            var valorReferencia = ObterValorReferencia(corrida);
            var valorMotorista = Math.Round(valorReferencia * corrida.ObterPercentualMotorista(DateTime.UtcNow), 2);

            return new CorridaResponse(
                corrida.Id,
                corrida.ClienteId,
                corrida.MotoristaId,
                MapearEnderecoResponse(corrida.Origem),
                MapearEnderecoResponse(corrida.Destino),
                corrida.DistanciaEstimadaKm,
                corrida.DistanciaRealKm,
                corrida.FaixaContratada,
                corrida.Categoria,
                valorReferencia,
                valorMotorista,
                corrida.TipoConsumo,
                corrida.Status,
                corrida.DataSolicitacao,
                avisosEndereco,
                corrida.TipoVeiculo,
                corrida.TipoServico,
                corrida.VeiculoEntrega,
                corrida.DescricaoCarga,
                corrida.QuantidadeCaixas,
                corrida.PesoEstimadoKg,
                corrida.PrecisaAjudante
            );
        }

        // Fórmula de Haversine — mesma usada em MotoristaService pra "motoristas próximos", aqui pra
        // conferir se o motorista já chegou perto do destino antes de deixar finalizar a corrida.
        private static double CalcularDistanciaKm(double lat1, double lon1, double lat2, double lon2)
        {
            const double raioTerraKm = 6371;

            var dLat = ParaRadianos(lat2 - lat1);
            var dLon = ParaRadianos(lon2 - lon1);

            var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                    Math.Cos(ParaRadianos(lat1)) * Math.Cos(ParaRadianos(lat2)) *
                    Math.Sin(dLon / 2) * Math.Sin(dLon / 2);

            var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));

            return raioTerraKm * c;
        }

        private static double ParaRadianos(double graus) => graus * Math.PI / 180;
    }
}