using TransportesApp.Domain.Enums;

namespace TransportesApp.Domain.ValueObjects
{
    // Catálogo fixo dos planos de assinatura, no mesmo espírito de FaixaDistancia: os 3 planos são
    // conhecidos e não mudam a cada request, então não tem tabela pra isso — só a assinatura em si
    // (quem assinou qual plano) é que fica no banco, ver AssinaturaPlano.
    public sealed class PlanoAssinatura
    {
        public TipoPlano Tipo { get; }
        public string Nome { get; }
        public decimal PrecoMensal { get; }
        public IReadOnlyList<string> Beneficios { get; }

        // Cor da corrida que o plano dá de graça 1x por mês (não acumulável) — null quando o plano
        // não tem esse benefício. A regra de liberação (precisa de 1 corrida paga no mês antes de
        // poder usar a grátis) e o controle mensal ficam em AssinaturaPlano, não aqui: isso aqui é só
        // o catálogo fixo, sem estado.
        public CorFaixa? CorGratisPorMes { get; }

        // Desconto aplicado na compra de pacotes de corrida (ver PacoteCorridasService.CriarAsync) —
        // estruturado à parte do texto em Beneficios pra não precisar fazer parsing de string pra
        // aplicar o valor de verdade.
        public decimal PercentualDescontoPacotes { get; }

        // O desconto do plano vale só pra algumas corridas de cada pacote (as demais saem a preço
        // cheio): 1 das 3 do pacote de 3, 1 das 5 do de 5 e 2 das 10 do de 10. Sem esse teto, um
        // desconto maior que a margem de ~15% da plataforma dava prejuízo em quem compra muito.
        public static int CorridasComDescontoPorPacote(int quantidade) => quantidade switch
        {
            3 => 1,
            5 => 1,
            10 => 2,
            _ => 0
        };

        public PlanoAssinatura(
            TipoPlano tipo, string nome, decimal precoMensal, IReadOnlyList<string> beneficios,
            CorFaixa? corGratisPorMes = null, decimal percentualDescontoPacotes = 0m)
        {
            Tipo = tipo;
            Nome = nome;
            PrecoMensal = precoMensal;
            Beneficios = beneficios;
            CorGratisPorMes = corGratisPorMes;
            PercentualDescontoPacotes = percentualDescontoPacotes;
        }

        private static readonly List<PlanoAssinatura> Planos = new()
        {
            new PlanoAssinatura(TipoPlano.Basico, "Básico", 0m, new[]
            {
                "Peça corridas quando precisar",
                "Pagamento avulso ou por pacote de corridas",
                "Suporte por e-mail",
            }),
            new PlanoAssinatura(TipoPlano.Plus, "Plus", 19.90m, new[]
            {
                "10% de desconto em parte das corridas dos pacotes (1 corrida nos pacotes de 3 e de 5 e 2 no de 10)",
                "Suporte prioritário por chat",
                "Cancelamento gratuito em até 5 minutos",
            }, percentualDescontoPacotes: 0.10m),
            new PlanoAssinatura(TipoPlano.Premium, "Premium", 39.90m, new[]
            {
                "15% de desconto em parte das corridas dos pacotes (1 corrida nos pacotes de 3 e de 5 e 2 no de 10)",
                "Suporte prioritário 24 horas",
                "Cancelamento gratuito em até 15 minutos",
                "Prioridade na fila de motoristas em horário de pico",
                "1 corrida azul grátis por mês (não acumulável) — faça 1 corrida paga no mês pra liberar",
            }, CorFaixa.Azul, percentualDescontoPacotes: 0.15m),
            new PlanoAssinatura(TipoPlano.Diamante, "Diamante", 59.90m, new[]
            {
                "25% de desconto em parte das corridas dos pacotes (1 corrida nos pacotes de 3 e de 5 e 2 no de 10)",
                "Suporte prioritário 24 horas",
                "Cancelamento gratuito em até 20 minutos",
                "Prioridade máxima na fila de motoristas em horário de pico",
                "1 corrida amarela grátis por mês (não acumulável) — faça 1 corrida paga no mês pra liberar",
            }, CorFaixa.Amarela, percentualDescontoPacotes: 0.25m),
        };

        public static IReadOnlyList<PlanoAssinatura> ListarTodos() => Planos.AsReadOnly();

        public static PlanoAssinatura ObterPorTipo(TipoPlano tipo) => Planos.First(p => p.Tipo == tipo);
    }
}
