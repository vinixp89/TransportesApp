using Microsoft.Extensions.Logging;
using TransportesApp.Domain.Common;
using TransportesApp.Domain.Entities;
using TransportesApp.Domain.Enums;
using TransportesApp.Domain.Interfaces;
using TransportesApp.Domain.ValueObjects;

namespace TransportesApp.Application.Services
{
    // Despacho das entregas/mudanças, rodado a cada poucos segundos junto com o das corridas Executivo
    // (ver DespachoCorridasExecutivoBackgroundService):
    //  - assim que a entrega fica disponível (pagamento aprovado), avisa por push (alta prioridade) só os
    //    motoristas online que fazem entregas com o veículo pedido e estão a até RaioKm da origem —
    //    motorista que só faz transporte de pessoas nunca recebe;
    //  - passados TempoReenvio sem aceite, reenvia o aviso pro mesmo grupo;
    //  - passados TempoLimite sem aceite, cancela e devolve o que o cliente pagou. Mais longo que o das
    //    corridas Executivo porque entrega de caminhão/furgão tem poucos motoristas.
    // Sem bônus de aceite rápido: o repasse é o padrão (85%).
    public class DespachoEntregasService
    {
        public const double RaioKm = 5;
        public static readonly TimeSpan TempoReenvio = TimeSpan.FromMinutes(2);
        public static readonly TimeSpan TempoLimite = TimeSpan.FromMinutes(15);

        private readonly ICorridaRepository _corridaRepository;
        private readonly IMotoristaRepository _motoristaRepository;
        private readonly IClienteRepository _clienteRepository;
        private readonly PushNotificationService _pushNotificationService;
        private readonly NotificacaoService _notificacaoService;
        private readonly CorridaService _corridaService;
        private readonly ILogger<DespachoEntregasService> _logger;

        public DespachoEntregasService(
            ICorridaRepository corridaRepository,
            IMotoristaRepository motoristaRepository,
            IClienteRepository clienteRepository,
            PushNotificationService pushNotificationService,
            NotificacaoService notificacaoService,
            CorridaService corridaService,
            ILogger<DespachoEntregasService> logger)
        {
            _corridaRepository = corridaRepository;
            _motoristaRepository = motoristaRepository;
            _clienteRepository = clienteRepository;
            _pushNotificationService = pushNotificationService;
            _notificacaoService = notificacaoService;
            _corridaService = corridaService;
            _logger = logger;
        }

        public async Task ProcessarAsync()
        {
            var agora = DateTime.UtcNow;
            var entregas = await _corridaRepository.ListarSolicitadasPorServicoAsync(TipoServico.Entrega);

            foreach (var entrega in entregas)
            {
                if (entrega.DataDisponivel is null || entrega.VeiculoEntrega is null)
                    continue;

                try
                {
                    var decorrido = agora - entrega.DataDisponivel.Value;

                    if (decorrido >= TempoLimite)
                        await CancelarPorFaltaDeMotoristaAsync(entrega);
                    else if (entrega.AvisosMotoristasEnviados == 0)
                        await AvisarMotoristasAsync(entrega, reenvio: false);
                    else if (entrega.AvisosMotoristasEnviados == 1 && decorrido >= TempoReenvio)
                        await AvisarMotoristasAsync(entrega, reenvio: true);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Falha no despacho da entrega {CorridaId}", entrega.Id);
                }
            }
        }

        private async Task AvisarMotoristasAsync(Corrida entrega, bool reenvio)
        {
            var disponiveis = await _motoristaRepository.ListarDisponiveisAsync();
            var destinatarios = new List<Guid>();

            foreach (var motorista in disponiveis)
            {
                if (!motorista.AtendeEntregas
                    || motorista.VeiculoEntrega != entrega.VeiculoEntrega
                    || motorista.StatusConta != StatusContaMotorista.Ativa
                    || !motorista.FotosBasicasEnviadas
                    || motorista.LatitudeAtual is null || motorista.LongitudeAtual is null)
                    continue;

                var distancia = Geo.DistanciaKm(
                    motorista.LatitudeAtual.Value, motorista.LongitudeAtual.Value,
                    entrega.Origem.Latitude, entrega.Origem.Longitude);

                if (distancia <= RaioKm)
                    destinatarios.Add(motorista.UsuarioId);
            }

            var veiculo = TabelaEntrega.ObterNome(entrega.VeiculoEntrega!.Value);
            var titulo = reenvio ? "📦 Entrega ainda disponível" : "📦 Nova entrega perto de você";
            var mensagem = reenvio
                ? $"{veiculo}, {entrega.DistanciaEstimadaKm:0.#} km. Ela ainda espera um motorista — aceite agora!"
                : $"{veiculo}{(entrega.PrecisaAjudante ? " + ajudante" : "")}, {entrega.DistanciaEstimadaKm:0.#} km, {entrega.QuantidadeCaixas ?? 0} caixas, ~{entrega.PesoEstimadoKg:0.#} kg. {Resumir(entrega.DescricaoCarga)}";

            await _pushNotificationService.EnviarParaUsuariosAsync(
                destinatarios, TipoUsuario.Motorista, titulo, mensagem, altaPrioridade: true);

            // Registra o aviso mesmo sem destinatários — senão o serviço tentaria de novo a cada ciclo.
            entrega.RegistrarAvisoMotoristas();
            await _corridaRepository.AtualizarAsync(entrega);
        }

        private static string Resumir(string? descricao)
        {
            if (string.IsNullOrWhiteSpace(descricao))
                return "Toque para ver os detalhes.";

            var texto = descricao.Trim();
            return texto.Length <= 80 ? texto : texto[..80] + "…";
        }

        private async Task CancelarPorFaltaDeMotoristaAsync(Corrida entrega)
        {
            await _corridaService.CancelarAsync(entrega.Id, sempreReembolsar: true);

            const string titulo = "Não encontramos motorista";
            var mensagem =
                $"Nenhum motorista aceitou sua entrega em {(int)TempoLimite.TotalMinutes} minutos, então ela foi cancelada e o que você pagou foi devolvido.";

            await _notificacaoService.CriarAsync(entrega.ClienteId, titulo, mensagem, TipoNotificacao.Geral);

            var cliente = await _clienteRepository.ObterPorIdAsync(entrega.ClienteId);
            if (cliente is not null)
            {
                await _pushNotificationService.EnviarParaUsuariosAsync(
                    new[] { cliente.UsuarioId }, TipoUsuario.Cliente, titulo, mensagem);
            }
        }
    }
}
