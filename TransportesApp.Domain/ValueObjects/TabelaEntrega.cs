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
            [CategoriaEntrega.Moto]          = new[] { 7.90m, 12.90m, 18.90m, 24.90m, 39.90m, 54.90m, 69.90m },
            [CategoriaEntrega.CarroPequeno]  = new[] { 10.90m, 17.90m, 25.90m, 33.90m, 53.90m, 74.90m, 94.90m },
            [CategoriaEntrega.Furgao]        = new[] { 15.90m, 25.90m, 37.90m, 49.90m, 79.90m, 109.90m, 139.90m },
            [CategoriaEntrega.Caminhao34]    = new[] { 100m, 160m, 230m, 305m, 490m, 670m, 855m },
            [CategoriaEntrega.CaminhaoTruck] = new[] { 150m, 240m, 350m, 465m, 740m, 1020m, 1295m },
        };

        public static decimal ObterPreco(CategoriaEntrega veiculo, CorFaixa faixa) => Precos[veiculo][(int)faixa];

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
