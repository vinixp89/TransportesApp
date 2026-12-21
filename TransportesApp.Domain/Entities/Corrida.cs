using TransportesApp.Domain.Enums;
using TransportesApp.Domain.ValueObjects;

namespace TransportesApp.Domain.Entities
{
    public class Corrida
    {
        public Guid Id { get; private set; }
        public Guid ClienteId { get; private set; }
        public Guid? MotoristaId { get; private set; }
        public Endereco Origem { get; private set; } = default!;

        public Endereco Destino { get; private set; } = default!;
        public double DistanciaEstimadaKm { get; private set; }

        public double? DistanciaRealKm { get; private set; }
        public CorFaixa FaixaContratada { get; private set; }
        public CategoriaCorrida Categoria { get; private set; }
        // Carro por padrão (corridas anteriores à moto) — só motorista do mesmo tipo vê e aceita a
        // corrida (ver CorridaService.ListarPendentesAsync/AtribuirMotoristaAsync).
        public TipoVeiculo TipoVeiculo { get; private set; }

        // Entrega/mudança de carga em vez de passageiro (ver CriarEntrega): VeiculoEntrega é a classe de
        // veículo que o cliente escolheu (só motorista de entregas com esse veículo recebe a chamada) e
        // DescricaoCarga diz o que vai ser levado. Passageiro (padrão) deixa os dois vazios.
        public TipoServico TipoServico { get; private set; }
        public CategoriaEntrega? VeiculoEntrega { get; private set; }
        public string? DescricaoCarga { get; private set; }
        // Dados da carga informados pelo cliente na entrega/mudança: quantidade de caixas, peso estimado
        // e se precisa de ajudante (+50% no valor, ver TabelaEntrega.AcrescimoAjudante).
        public int? QuantidadeCaixas { get; private set; }
        public decimal? PesoEstimadoKg { get; private set; }
        public bool PrecisaAjudante { get; private set; }
        public TipoConsumo TipoConsumo { get; private set; }

        public Guid? PacoteCorridasId { get; private set; }
        public decimal? ValorExcedente { get;private set; }    
        public StatusCorrida Status { get; private set; }
        public DateTime DataSolicitacao { get; private set; }
        public DateTime DataFinalizacao { get; private set; }

        // Gerado quando o motorista aceita a corrida — o cliente vê esse código no app e fala ele
        // de viva voz pro motorista, que precisa digitar certo pra poder iniciar a viagem. Evita
        // que o motorista errado (ou ninguém) inicie a corrida de outra pessoa.
        public string? CodigoConfirmacao { get; private set; }

        // Despacho das corridas Executivo (ver DespachoCorridasExecutivoService): DataDisponivel é o
        // momento em que a corrida ficou visível pros motoristas (Solicitada — pagamento confirmado, ou
        // direto na criação em corrida por pacote/benefício) e serve de relógio pro aceite rápido e pro
        // cancelamento por falta de motorista. AvisosMotoristasEnviados conta os push já mandados
        // (1 = aviso inicial, 2 = reenvio). null/0 em corridas anteriores a esse recurso.
        public DateTime? DataDisponivel { get; private set; }
        public int AvisosMotoristasEnviados { get; private set; }

        // Percentual do valor da corrida que fica com o motorista, gravado na hora do aceite — 90% se
        // for Executivo aceita dentro de JanelaAceiteRapido, 85% no resto. null em corridas antigas
        // (e nunca aceitas), que caem no padrão (ver ObterPercentualMotorista).
        public decimal? PercentualMotorista { get; private set; }

        public const decimal PercentualPadraoMotorista = 0.85m;
        public const decimal PercentualAceiteRapido = 0.90m;
        public static readonly TimeSpan JanelaAceiteRapido = TimeSpan.FromSeconds(60);

        protected Corrida() { }


        public Corrida(Guid clienteId,Endereco origem,Endereco destino,double distanciaEstimadaKm, FaixaDistancia faixa, TipoConsumo tipoConsumo,
             Guid? pacoteCorridasId, CategoriaCorrida categoria = CategoriaCorrida.Normal, TipoVeiculo tipoVeiculo = TipoVeiculo.Carro)
        {
            if (tipoVeiculo == TipoVeiculo.Moto && categoria == CategoriaCorrida.Executivo)
                throw new ArgumentException("A categoria Executivo é só para carro.");


            if (tipoConsumo == TipoConsumo.Pacote && pacoteCorridasId is null)
                throw new ArgumentException("Corrida por pacote  precisa informa  o PacoteCorridasId");

            Id = Guid.NewGuid();
            ClienteId = clienteId;
            Origem = origem;
            Destino = destino;
            DistanciaEstimadaKm = distanciaEstimadaKm;
            FaixaContratada = faixa.Cor;
            Categoria = categoria;
            TipoVeiculo = tipoVeiculo;
            TipoConsumo = tipoConsumo;
            // Em corrida avulsa, ignora qualquer pacoteCorridasId que venha no request (ex: o Guid de
            // exemplo que o Swagger preenche sozinho) — só grava o Id do pacote quando o consumo é por Pacote.
            // Sem isso, um Guid "lixo" nesse campo tenta ser salvo e quebra a FK com PacotesCorridas.
            PacoteCorridasId = tipoConsumo == TipoConsumo.Pacote ? pacoteCorridasId : null;
            // Corrida avulsa precisa de pagamento (Mercado Pago) antes de ficar visível pros
            // motoristas — nasce em AguardandoPagamento e só vira Solicitada quando o pagamento for
            // aprovado (ver ConfirmarPagamento, chamado por PagamentoService). Pacote e BeneficioPlano
            // já foram pagos/liberados antes (compra do pacote, assinatura do plano), então pulam
            // direto pra Solicitada, como sempre foi.
            Status = tipoConsumo == TipoConsumo.Avulsa ? StatusCorrida.AguardandoPagamento : StatusCorrida.Solicitada;
            DataSolicitacao = DateTime.UtcNow;
            DataDisponivel = Status == StatusCorrida.Solicitada ? DataSolicitacao : null;


        }

        // Entrega/mudança: sempre avulsa (paga no Pix/cartão antes de aparecer pros motoristas), categoria
        // Normal e sem pacote/benefício de plano. A faixa vem da distância, como nas corridas; quem calcula
        // o preço é a TabelaEntrega.
        public const int TamanhoMaximoDescricaoCarga = 300;

        public static Corrida CriarEntrega(
            Guid clienteId, Endereco origem, Endereco destino, double distanciaEstimadaKm, FaixaDistancia faixa,
            CategoriaEntrega veiculo, string descricaoCarga, int quantidadeCaixas, decimal pesoEstimadoKg,
            bool precisaAjudante = false)
        {
            if (string.IsNullOrWhiteSpace(descricaoCarga))
                throw new ArgumentException("Descreva o que vai ser levado.");

            if (descricaoCarga.Trim().Length > TamanhoMaximoDescricaoCarga)
                throw new ArgumentException($"A descrição da carga pode ter no máximo {TamanhoMaximoDescricaoCarga} caracteres.");

            if (quantidadeCaixas is < 0 or > 999)
                throw new ArgumentException("Informe a quantidade de caixas (0 se for só móveis ou volumes soltos).");

            if (pesoEstimadoKg is <= 0 or > 50000)
                throw new ArgumentException("Informe o peso estimado da carga em kg.");

            var limiteKg = TabelaEntrega.PesoMaximoKg(veiculo);
            if (pesoEstimadoKg > limiteKg)
                throw new ArgumentException(
                    $"O peso informado ({pesoEstimadoKg:0.#} kg) passa do limite do veículo escolhido (até {limiteKg:0.#} kg). Escolha um veículo maior.");

            var corrida = new Corrida(clienteId, origem, destino, distanciaEstimadaKm, faixa, TipoConsumo.Avulsa, null);
            corrida.TipoServico = TipoServico.Entrega;
            corrida.QuantidadeCaixas = quantidadeCaixas;
            corrida.PesoEstimadoKg = Math.Round(pesoEstimadoKg, 1);
            corrida.PrecisaAjudante = precisaAjudante;
            corrida.VeiculoEntrega = veiculo;
            corrida.DescricaoCarga = descricaoCarga.Trim();

            return corrida;
        }

        // Chamado por PagamentoService quando o Mercado Pago confirma o pagamento de uma corrida
        // avulsa — só a partir daqui ela fica visível pros motoristas (ver
        // CorridaService.ListarPendentesAsync, que filtra por Status == Solicitada).
        public void ConfirmarPagamento()
        {
            if (Status != StatusCorrida.AguardandoPagamento)
                throw new InvalidOperationException("Essa corrida não está aguardando pagamento.");

            Status = StatusCorrida.Solicitada;
            DataDisponivel = DateTime.UtcNow;
        }

        // Chamado por PagamentoService quando o Mercado Pago recusa/cancela o pagamento — a corrida
        // nunca chegou a ficar visível pra ninguém, então não tem nada pra reverter além de marcar
        // como cancelada.
        public void CancelarPorPagamentoRecusado()
        {
            if (Status != StatusCorrida.AguardandoPagamento)
                throw new InvalidOperationException("Essa corrida não está aguardando pagamento.");

            Status = StatusCorrida.Cancelada;
        }

        public void AtribuirMotorista(Guid motoristaId) 
        {

            if (Status != StatusCorrida.Solicitada)
                throw new InvalidOperationException("Só é possível atribuir  motorista a uma corrida solicitada");
            PercentualMotorista = ObterPercentualMotorista(DateTime.UtcNow);
            MotoristaId = motoristaId;
            CodigoConfirmacao = GerarCodigoConfirmacao();
            Status = StatusCorrida.Confirmada;


        }

        // Percentual do motorista: o gravado no aceite, ou — enquanto a corrida ainda espera motorista —
        // o que ele ganharia se aceitasse agora (90% dentro da janela do Executivo, 85% fora dela).
        public decimal ObterPercentualMotorista(DateTime agora)
        {
            if (PercentualMotorista is not null)
                return PercentualMotorista.Value;

            if (Status == StatusCorrida.Solicitada
                && Categoria == CategoriaCorrida.Executivo
                && DataDisponivel is not null
                && agora - DataDisponivel.Value <= JanelaAceiteRapido)
                return PercentualAceiteRapido;

            return PercentualPadraoMotorista;
        }

        public void RegistrarAvisoMotoristas() => AvisosMotoristasEnviados++;

        // O motorista só consegue iniciar a viagem informando o código de 4 dígitos que o cliente
        // vê no app dele — confirma que é o motorista certo, na frente do cliente certo.
        public void IniciarViagem(string codigoInformado)
        {

            if (Status != StatusCorrida.Confirmada)
                throw new InvalidOperationException("Corrida precisa estar confirmada para iniiciar a viagem");

            if (string.IsNullOrWhiteSpace(codigoInformado) || codigoInformado != CodigoConfirmacao)
                throw new InvalidOperationException("Código de confirmação incorreto. Peça pro cliente informar o código de 4 dígitos.");

            Status = StatusCorrida.EmAndamento;



        }

        private static string GerarCodigoConfirmacao() => Random.Shared.Next(0, 10000).ToString("D4");
        public bool FinalizarCorrida(double distanciaReal)
        {
            if (Status != StatusCorrida.EmAndamento)
                throw new InvalidOperationException("Corrida precisa está em andamento para ser finalizada");

            DistanciaRealKm = distanciaReal;
            var faixaReal = FaixaDistancia.ClassificarPorDistancia(distanciaReal);
            var estouroFaixa = faixaReal.Cor != FaixaContratada;

            Status = StatusCorrida.Finalizada;
            DataFinalizacao = DateTime.UtcNow;

            return estouroFaixa;

        }

        public void RegistrarExcedente(decimal valor)  => ValorExcedente =valor;

        // Regra de negócio de cancelamento: corrida em andamento não pode mais ser cancelada por aqui
        // (só finalizada normalmente) — só dá pra cancelar enquanto ainda está Solicitada ou Confirmada.
        //
        // sempreReembolsar é passado por quem chama (ver CorridaService.CancelarAsync) e indica se quem
        // está cancelando NÃO é o cliente (motorista ou Admin) — nesse caso o cancelamento sempre dá
        // direito a reembolso/devolução do que já foi consumido, porque não foi o cliente quem desistiu.
        //
        // Devolve true quando o cancelamento dá direito a reverter o que já foi debitado/consumido
        // (saldo da carteira, corrida do pacote, benefício do plano) — reversão só acontece enquanto a
        // corrida ainda estava Solicitada (sem motorista atribuído) OU quando sempreReembolsar é true.
        // Cliente cancelando uma corrida já Confirmada (com motorista atribuído) não tem direito a
        // devolução: é a "taxa" de cancelamento tardio, que aqui é simplesmente não devolver o que já
        // foi gasto, em vez de cobrar algo novo.
        public bool Cancelar(bool sempreReembolsar)
        {

            if (Status is StatusCorrida.Finalizada or StatusCorrida.Cancelada or StatusCorrida.EmAndamento)
                throw new InvalidOperationException("Corrida em andamento, finalizada ou já cancelada não pode ser cancelada");

            var deveReverterConsumo = Status == StatusCorrida.Solicitada || sempreReembolsar;

            Status = StatusCorrida.Cancelada;

            return deveReverterConsumo;
        }






    }
}
