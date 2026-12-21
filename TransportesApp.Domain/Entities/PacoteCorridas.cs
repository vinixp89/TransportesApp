using TransportesApp.Domain.Enums;
using TransportesApp.Domain.ValueObjects;

namespace TransportesApp.Domain.Entities
{
    // Um pacote é sempre de uma faixa específica (ex: "pacote de 5 corridas Azuis") — só pode ser
    // usado em corridas que caiam nessa mesma faixa de distância.
    public class PacoteCorridas
    {
        public Guid Id { get; private set; }
        public Guid ClienteId { get; private set; }
        public CorFaixa Faixa { get; private set; }
        // Executivo desde a adição do #27 — antes disso, todo pacote era implicitamente Normal (valor
        // 0 do enum), o que preserva o significado de pacotes já comprados sem precisar de migração
        // de dados. Um pacote Executivo só pode ser usado numa corrida Executivo da mesma faixa (ver
        // CorridaService.ValidarPacoteAsync).
        public CategoriaCorrida Categoria { get; private set; }
        // Carro por padrão (pacotes anteriores à moto). Pacote de moto só vale em corrida de moto e
        // vice-versa (ver CorridaService.ValidarPacoteAsync).
        public TipoVeiculo TipoVeiculo { get; private set; }
        public int QuantidadeTotal { get; private set; }
        public int QuantidadeUsada { get; private set; }
        public decimal PrecoPago { get; private set; }
        // Quantas corridas deste pacote foram vendidas com o desconto do plano (as demais, de preço
        // cheio) — soma por mês pra respeitar PlanoAssinatura.LimiteCorridasComDescontoPorMes.
        public int QuantidadeComDesconto { get; private set; }
        public DateTime DataCompra { get; private set; }
        // Marca pacotes concedidos de graça pela empresa (promoção de lançamento — ver
        // PromocaoLancamentoService). Corrida cancelada desse pacote não devolve a corrida pro
        // cliente (ver CorridaService.ReverterConsumoAsync) e o pacote não pode ser doado (ver
        // DoacaoService) — sem isso, dava pra cancelar a corrida de brinde repetidamente ou doar
        // ela pra outra conta e converter o presente em algo que não era a intenção da promoção.
        public bool EhPromocional { get; private set; }

        // Compra paga via Mercado Pago (ver PacoteCorridasService.IniciarCompraAsync /
        // IniciarCompraPixAsync) começa com Pago=false — o pacote só fica utilizável de verdade
        // depois que o pagamento confirma (ver PagamentoService.AplicarEfeitoColateralAsync). Doação
        // e promoção de lançamento nascem já pagas (o custo já foi coberto em outro lugar: a carteira
        // de quem doou, ou a empresa no caso da promoção).
        public bool Pago { get; private set; }

        public int QuantidadeRestante => QuantidadeTotal - QuantidadeUsada;
        public bool TemCorridaDisponivel => Pago && QuantidadeRestante > 0;

        protected PacoteCorridas() { }

        // percentualDesconto vem do plano de assinatura ativo do cliente, se tiver (ver
        // PlanoAssinatura.PercentualDescontoPacotes e PacoteCorridasService) — 0 pra quem não tem
        // plano com desconto. Aplicado aqui, não no controller/service, pra garantir que o preço
        // registrado sempre reflita exatamente o que foi cobrado. pago=false pra compra via
        // Mercado Pago (ver ConfirmarPagamento) — nunca deve ficar exposto num endpoint que cria o
        // pacote já utilizável sem cobrar nada.
        public PacoteCorridas(
            Guid clienteId, CorFaixa faixa, int quantidade, decimal percentualDesconto = 0m, bool pago = false,
            CategoriaCorrida categoria = CategoriaCorrida.Normal, TipoVeiculo tipoVeiculo = TipoVeiculo.Carro,
            int unidadesComDescontoDisponiveis = int.MaxValue)
        {
            if (tipoVeiculo == TipoVeiculo.Moto && categoria == CategoriaCorrida.Executivo)
                throw new ArgumentException("A categoria Executivo é só para carro.");

            if (!FaixaDistancia.TamanhosPacoteDisponiveis.Contains(quantidade))
                throw new ArgumentException(
                    $"Pacote de {quantidade} corridas não é um tamanho disponível. Tamanhos válidos: {string.Join(", ", FaixaDistancia.TamanhosPacoteDisponiveis)}.");

            if (percentualDesconto is < 0m or >= 1m)
                throw new ArgumentException("Percentual de desconto inválido.");

            var faixaDistancia = FaixaDistancia.ObterPorCor(faixa);

            Id = Guid.NewGuid();
            ClienteId = clienteId;
            Faixa = faixa;
            Categoria = categoria;
            TipoVeiculo = tipoVeiculo;
            QuantidadeTotal = quantidade;
            QuantidadeUsada = 0;
            // Preço fica travado no momento da compra — se o preço avulso da faixa ou o plano do
            // cliente mudarem depois, não afeta pacotes já comprados.
            // O desconto vale só pras corridas que ainda cabem no teto mensal do plano; as demais saem a
            // preço cheio (ver PlanoAssinatura.LimiteCorridasComDescontoPorMes).
            var comDesconto = percentualDesconto > 0
                ? Math.Min(quantidade, Math.Max(0, unidadesComDescontoDisponiveis))
                : 0;
            var precoUnitario = faixaDistancia.ObterPreco(categoria, tipoVeiculo);
            QuantidadeComDesconto = comDesconto;
            PrecoPago = Math.Round(
                precoUnitario * (comDesconto * (1 - percentualDesconto) + (quantidade - comDesconto)),
                2, MidpointRounding.AwayFromZero);
            DataCompra = DateTime.UtcNow;
            Pago = pago;
        }

        // Sempre quantidade 1 (doação e promoção de lançamento nunca criam pacote com mais de 1
        // corrida) — sem esse parâmetro aqui, a assinatura ficava idêntica à do construtor público
        // acima (mesmos tipos: Guid, CorFaixa, int, decimal, bool) e o C# não compilava (CS0111).
        private PacoteCorridas(Guid clienteId, CorFaixa faixa, decimal precoPago, bool ehPromocional)
        {
            Id = Guid.NewGuid();
            ClienteId = clienteId;
            Faixa = faixa;
            QuantidadeTotal = 1;
            QuantidadeUsada = 0;
            PrecoPago = precoPago;
            DataCompra = DateTime.UtcNow;
            EhPromocional = ehPromocional;
            Pago = true;
        }

        // Chamado quando o Mercado Pago confirma o pagamento da compra (ver
        // PagamentoService.AplicarEfeitoColateralAsync) — só a partir daqui o pacote passa a valer
        // pra usar em corridas (ver TemCorridaDisponivel).
        public void ConfirmarPagamento()
        {
            Pago = true;
        }

        // Pacote de 1 corrida criado por uma doação (ver DoacaoService.DoarAsync) — sempre quantidade 1,
        // por isso não passa pelas regras de TamanhosPacoteDisponiveis (que só valem pra compra na loja).
        // O preço registrado é o avulso da faixa, já debitado da carteira de quem doou.
        public static PacoteCorridas CriarDoacao(Guid clienteId, CorFaixa faixa)
        {
            var precoAvulso = FaixaDistancia.ObterPorCor(faixa).PrecoAvulso;
            return new PacoteCorridas(clienteId, faixa, precoPago: precoAvulso, ehPromocional: false);
        }

        // Pacote de 1 corrida concedido de graça pela empresa (promoção de lançamento — ver
        // PromocaoLancamentoService). PrecoPago fica 0 porque o cliente não pagou nada — o custo é
        // absorvido pela empresa na hora em que a corrida é aceita por um motorista.
        public static PacoteCorridas CriarPromocional(Guid clienteId, CorFaixa faixa)
        {
            return new PacoteCorridas(clienteId, faixa, precoPago: 0m, ehPromocional: true);
        }

        // Consome uma corrida do pacote. Chamado quando uma corrida por pacote é criada.
        public void UsarCorrida()
        {
            if (!TemCorridaDisponivel)
                throw new InvalidOperationException("Este pacote não tem corridas disponíveis.");

            QuantidadeUsada++;
        }

        // Reverte um UsarCorrida() — chamado quando uma corrida por pacote é cancelada com direito a
        // reembolso (ver Corrida.Cancelar e CorridaService.ReverterConsumoAsync). Nunca deixa
        // QuantidadeUsada ficar negativa.
        public void DevolverCorrida()
        {
            if (QuantidadeUsada <= 0)
                throw new InvalidOperationException("Este pacote não tem corridas usadas para devolver.");

            QuantidadeUsada--;
        }
    }
}
