using TransportesApp.Domain.Enums;

namespace TransportesApp.Domain.ValueObjects
{
    // Preços das entregas/mudanças: um valor por faixa de distância (mesmas faixas das corridas, ver
    // FaixaDistancia) e por classe de veículo — o mesmo preço fixo, sem tarifa dinâmica. Tabela
    // combinada com o dono do app (era a da prévia "Transportes e mudança" do app Cliente).
    public static class TabelaEntrega
    {
        // Ordem dos valores: Azul, Amarela, Laranja, Vermelha, Rosa, Verde, Roxa (a ordem de CorFaixa).
        private static readonly Dictionary<CategoriaEntrega, decimal[]> Precos = new()
        {
            // Tabela de dezembro/2026: moto = moto de corrida (a Roxa, que a moto de corrida não atende,
            // custa 79,90 na entrega), carro = carro Normal, furgão = 1,5x o carro (~R$ 3/km).
            // Caminhões ficam fora da regra de ~R$ 2/km (diesel + ajudante).
            [CategoriaEntrega.Moto]          = new[] { 8.90m, 15.90m, 23.90m, 31.90m, 49.90m, 64.90m, 79.90m },
            [CategoriaEntrega.CarroPequeno]  = new[] { 10.90m, 20.90m, 30.90m, 40.90m, 60.90m, 80.90m, 100.90m },
            [CategoriaEntrega.Furgao]        = new[] { 16.90m, 29.90m, 44.90m, 59.90m, 89.90m, 119.90m, 149.90m },
            [CategoriaEntrega.Caminhao34]    = new[] { 100m, 160m, 230m, 305m, 490m, 670m, 855m },
            [CategoriaEntrega.CaminhaoTruck] = new[] { 150m, 240m, 350m, 465m, 740m, 1020m, 1295m },
        };

        // Com ajudante (o motorista leva alguém pra carregar/descarregar) o valor da entrega sobe 50%.
        public const decimal AcrescimoAjudante = 0.5m;

        public static decimal ObterPreco(CategoriaEntrega veiculo, CorFaixa faixa, bool precisaAjudante = false)
        {
            var preco = Precos[veiculo][(int)faixa];

            return precisaAjudante
                ? Math.Round(preco * (1 + AcrescimoAjudante), 2, MidpointRounding.AwayFromZero)
                : preco;
        }

        // Peso máximo (kg) que cada classe de veículo leva — o pedido que passa disso é recusado (ver
        // Corrida.CriarEntrega). O app Cliente tem a mesma tabela pra bloquear antes de enviar.
        public static decimal PesoMaximoKg(CategoriaEntrega veiculo) => veiculo switch
        {
            CategoriaEntrega.Moto => 5m,
            CategoriaEntrega.CarroPequeno => 50m,
            CategoriaEntrega.Furgao => 100m,
            CategoriaEntrega.Caminhao34 => 200m,
            CategoriaEntrega.CaminhaoTruck => 400m,
            _ => 0m
        };

        public static IReadOnlyList<CategoriaEntrega> ListarVeiculos() => Precos.Keys.ToList();

        public static string ObterNome(CategoriaEntrega veiculo) => veiculo switch
        {
            CategoriaEntrega.Moto => "Moto",
            CategoriaEntrega.CarroPequeno => "Carro",
            CategoriaEntrega.Furgao => "Furgão",
            CategoriaEntrega.Caminhao34 => "Caminhão 3/4",
            CategoriaEntrega.CaminhaoTruck => "Caminhão truck",
            _ => veiculo.ToString()
        };
    }
}
