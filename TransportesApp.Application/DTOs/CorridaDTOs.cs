using TransportesApp.Domain.Enums;

namespace TransportesApp.Application.DTOs
{
    // Latitude/Longitude não são informadas pelo cliente: o backend sempre descobre sozinho a
    // partir do endereço em texto, usando o Geocoding do Google Maps.
    public record EnderecoRequest
        (
            string Logradouro,
            string Numero,
            string Bairro,
            string Cidade,
            string Estado,
            string? Complemento = null
        );

    // A distância não vem mais do cliente — o backend calcula via Google Maps a partir de Origem/Destino,
    // pra evitar que alguém manipule a requisição e informe uma distância falsa pra pagar menos.
    // Categoria vem por último com default Normal — apps já em produção que ainda não mandam esse
    // campo continuam funcionando sem quebrar (System.Text.Json usa o default do construtor quando a
    // propriedade não vem no JSON).
    public record CriarCorridasRequest
        (
            EnderecoRequest Origem,
            EnderecoRequest Destino,
            TipoConsumo TipoConsumo,
            Guid? PacoteCorridasId,
            CategoriaCorrida Categoria = CategoriaCorrida.Normal,
            // Ausente (apps antigos) = Carro. Moto é só da categoria Normal e vai até 40km.
            TipoVeiculo TipoVeiculo = TipoVeiculo.Carro
        );

    // Resposta de POST /Corridas/avulsa (ver CorridaService.IniciarCorridaAvulsaAsync) — a corrida já
    // existe (em AguardandoPagamento) mas só fica visível pro motorista depois que o cliente concluir
    // o checkout em CheckoutUrl. O app usa CorridaId pra levar o cliente pra tela de acompanhamento
    // assim que voltar do Mercado Pago.
    public record IniciarCorridaAvulsaResponse(Guid CorridaId, string CheckoutUrl);

    // Resposta de POST /Corridas/avulsa-pix — mesma ideia da avulsa comum, só que com o QR Code Pix
    // pronto pra mostrar na hora em vez de uma URL de checkout pra redirecionar. O app usa
    // PagamentoGatewayId pra fazer polling em /Pagamentos/sincronizar/{id} até o pagamento confirmar.
    public record IniciarCorridaAvulsaPixResponse(Guid CorridaId, string PagamentoGatewayId, string QrCodeCopiaCola, string QrCodeBase64);

    public record EnderecoResponse
        (
            string Logradouro,
            string Numero,
            string Bairro,
            string Cidade,
            string Estado,
            double Latitude,
            double Longitude,
            string? Complemento
        );

    public record CorridaResponse
        (
            Guid Id,
            Guid ClienteId,
            Guid? MotoristaId,
            EnderecoResponse Origem,
            EnderecoResponse Destino,
            double DistanciaEstimadaKm,
            double? DistanciaRealKm,
            CorFaixa FaixaContratada,
            CategoriaCorrida Categoria,
            // Valor de tabela da faixa contratada (o mesmo preço fixo, independente de ter sido paga
            // avulsa ou com pacote) — calculado a partir de FaixaDistancia, não é gravado no banco.
            decimal ValorReferencia,
            // Quanto o motorista recebe dessa corrida (ValorReferencia * percentual da plataforma,
            // ver CorridaService.PercentualMotorista) — calculado na hora, não gravado no banco.
            decimal ValorMotorista,
            TipoConsumo TipoConsumo,
            StatusCorrida Status,
            DateTime DataSolicitacao,
            // Só é preenchido na criação da corrida, quando o Google não teve certeza total de algum
            // endereço informado (correspondência parcial). Fica null nas demais consultas.
            IReadOnlyList<string>? AvisosEndereco = null,
            TipoVeiculo TipoVeiculo = TipoVeiculo.Carro,
            // Entrega/mudança (ver Corrida.CriarEntrega) — Passageiro e vazios nas corridas comuns.
            TipoServico TipoServico = TipoServico.Passageiro,
            CategoriaEntrega? VeiculoEntrega = null,
            string? DescricaoCarga = null,
            int? QuantidadeCaixas = null,
            decimal? PesoEstimadoKg = null,
            bool PrecisaAjudante = false
        );

    // Versão do CorridaResponse pro painel de Admin: troca os IDs de cliente/motorista (que sozinhos
    // não dizem nada numa tela) pelos dados que identificam quem é quem — nome/e-mail do cliente e
    // placa/modelo do motorista (motorista não tem "nome" no domínio, só os dados do veículo).
    public record CorridaAdminResponse
        (
            Guid Id,
            string ClienteNome,
            string ClienteEmail,
            string? MotoristaPlaca,
            string? MotoristaModelo,
            EnderecoResponse Origem,
            EnderecoResponse Destino,
            double DistanciaEstimadaKm,
            double? DistanciaRealKm,
            CorFaixa FaixaContratada,
            CategoriaCorrida Categoria,
            decimal ValorReferencia,
            decimal ValorMotorista,
            TipoConsumo TipoConsumo,
            StatusCorrida Status,
            DateTime DataSolicitacao,
            TipoVeiculo TipoVeiculo = TipoVeiculo.Carro,
            TipoServico TipoServico = TipoServico.Passageiro,
            CategoriaEntrega? VeiculoEntrega = null
        );

    // Localização atual do motorista atribuído à corrida — consultada pelo cliente pra acompanhar
    // o deslocamento no mapa depois que a corrida é confirmada (ver CorridasController).
    public record LocalizacaoMotoristaResponse(
        double? Latitude,
        double? Longitude,
        string PlacaVeiculo,
        string ModeloVeiculo
    );

    public record IniciarViagemRequest(string Codigo);

    public record FinalizarCorridaRequest(double DistanciaReal);

    public record FinalizarCorridaResponse(bool EstouroFaixa,CorridaResponse Corrida);

    // Calcula rota, faixa e valor SEM criar a corrida — usado pra mostrar uma tela de confirmação
    // ("essa corrida vai custar X, faixa Y — confirma?") antes de efetivamente solicitar. Sem Categoria
    // de propósito: devolve os dois valores (Normal e Executivo) de uma vez, pra tela deixar o cliente
    // comparar e escolher DEPOIS de ver o preço — a categoria escolhida só é informada na hora de criar
    // a corrida de verdade (ver CriarCorridaRequest).
    public record EstimarCorridaRequest(EnderecoRequest Origem, EnderecoRequest Destino);

    public record EstimarCorridaResponse
        (
            EnderecoResponse Origem,
            EnderecoResponse Destino,
            double DistanciaEstimadaKm,
            double? DuracaoEstimadaMinutos,
            CorFaixa Faixa,
            decimal ValorReferenciaNormal,
            decimal ValorReferenciaExecutivo,
            IReadOnlyList<string>? AvisosEndereco,
            // Preço da mesma viagem de moto — null quando passa de 40km (moto não atende).
            decimal? ValorReferenciaMoto = null
        );

    // Pedido de entrega/mudança (POST /Corridas/entregas/avulsa e /avulsa-pix): o cliente escolhe a
    // classe do veículo e descreve a carga; origem/destino e faixa funcionam como numa corrida.
    public record CriarEntregaRequest(
        EnderecoRequest Origem,
        EnderecoRequest Destino,
        CategoriaEntrega Veiculo,
        string DescricaoCarga,
        int QuantidadeCaixas = 0,
        decimal PesoEstimadoKg = 0,
        bool PrecisaAjudante = false);

    // Estimativa de entrega: PrecisaAjudante soma 50% aos preços devolvidos.
    public record EstimarEntregaRequest(EnderecoRequest Origem, EnderecoRequest Destino, bool PrecisaAjudante = false);

    // Valor é o total a pagar; ValorBase é o preço da entrega sem ajudante e ValorAjudante o acréscimo de 50%
    // (0 quando o cliente não pediu ajudante) — Valor = ValorBase + ValorAjudante.
    public record PrecoEntregaResponse(CategoriaEntrega Veiculo, string Nome, decimal Valor, decimal ValorBase = 0, decimal ValorAjudante = 0);

    // Resposta de POST /Corridas/entregas/estimar: a rota calculada e o preço fixo de cada classe de
    // veículo nessa distância, pro app mostrar as opções antes do cliente escolher e pagar.
    public record EstimarEntregaResponse
        (
            EnderecoResponse Origem,
            EnderecoResponse Destino,
            double DistanciaEstimadaKm,
            double? DuracaoEstimadaMinutos,
            CorFaixa Faixa,
            IReadOnlyList<PrecoEntregaResponse> Precos,
            IReadOnlyList<string>? AvisosEndereco
        );
}
