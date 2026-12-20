using TransportesApp.Domain.Enums;

namespace TransportesApp.Domain.ValueObjects
{
    public sealed class FaixaDistancia
    {

        public CorFaixa Cor { get; }
        public double KmMinimo { get; }

        public double? KmMaximo { get; }

        public decimal PrecoAvulso { get; }

        // Preço da mesma faixa de distância na categoria Executivo (veículo até 3 anos, sedan médio ou
        // SUV — ver AssinaturaMotoristaExecutivo) — só corrida avulsa por enquanto, pacotes e benefício de
        // plano continuam exclusivos da categoria Normal (ver CorridaService.CriarAsync).
        public decimal PrecoAvulsoExecutivo { get; }

        // Preço da moto (sempre categoria Normal) — null nas faixas acima de DistanciaMaximaMotoKm,
        // onde moto não é atendida (hoje só a Roxa, 40,1–50 km).
        public decimal? PrecoAvulsoMoto { get; }

        // Corrida de moto vai até esse limite (inclusive) — acima disso o cliente só pode pedir carro.
        public const double DistanciaMaximaMotoKm = 40;

        // Tamanhos de pacote de corridas disponíveis pra compra.
        public static readonly int[] TamanhosPacoteDisponiveis = { 3, 5, 10 };

        public FaixaDistancia(CorFaixa cor, double kmMinimo, double? kmMaximo, decimal precoAvulso, decimal precoAvulsoExecutivo, decimal? precoAvulsoMoto)
        {
            Cor = cor;
            KmMinimo = kmMinimo;
            KmMaximo = kmMaximo;
            PrecoAvulso = precoAvulso;
            PrecoAvulsoExecutivo = precoAvulsoExecutivo;
            PrecoAvulsoMoto = precoAvulsoMoto;
        }

        public bool Contem(double km) => km >= KmMinimo && (KmMaximo is null || km <= KmMaximo);

        public bool AtendeMoto => PrecoAvulsoMoto is not null;

        public decimal ObterPreco(CategoriaCorrida categoria, TipoVeiculo tipoVeiculo = TipoVeiculo.Carro)
        {
            if (tipoVeiculo == TipoVeiculo.Moto)
            {
                if (categoria == CategoriaCorrida.Executivo)
                    throw new InvalidOperationException("A categoria Executivo é só para carro.");

                return PrecoAvulsoMoto
                    ?? throw new InvalidOperationException($"A faixa {Cor} não é atendida por moto (limite de {DistanciaMaximaMotoKm:0}km).");
            }

            return categoria == CategoriaCorrida.Executivo ? PrecoAvulsoExecutivo : PrecoAvulso;
        }

        // Preço do pacote é proporcional ao avulso da categoria (sem desconto) — a margem por corrida
        // já é enxuta (15%), então dar desconto em pacote cortaria direto na margem.
        public decimal ObterPrecoPacote(int quantidade, CategoriaCorrida categoria = CategoriaCorrida.Normal, TipoVeiculo tipoVeiculo = TipoVeiculo.Carro)
        {
            if (!TamanhosPacoteDisponiveis.Contains(quantidade))
                throw new ArgumentException(
                    $"Pacote de {quantidade} corridas não é um tamanho disponível. Tamanhos válidos: {string.Join(", ", TamanhosPacoteDisponiveis)}.");

            return ObterPreco(categoria, tipoVeiculo) * quantidade;
        }

        private static readonly List<FaixaDistancia> Faixas = new()
        {
            // KmMinimo do Azul é 0 (não 1) de propósito: cobre corridas bem curtas (< 1km) que a
            // tabela não previa explicitamente, evitando um buraco sem faixa nenhuma.
            //
            // Tabela de dezembro/2026: carro Normal nunca abaixo de R$ 2,00 por km no fim de cada faixa
            // (preço fixo por faixa: R$ 2,00 × km máximo, arredondado pra ,90; o Azul fica em R$ 10,90 como
            // tarifa mínima), Executivo ≈ R$ 3,00/km e moto mais barata que o
            // carro (~80%, mantida de propósito abaixo de R$ 2/km). Colunas: carro Normal, carro Executivo, moto.
            new FaixaDistancia(CorFaixa.Azul,     0,    5,   10.90m,  17.90m,   8.90m),
            new FaixaDistancia(CorFaixa.Amarela,  5.1, 10,   20.90m,  29.90m,  15.90m),
            new FaixaDistancia(CorFaixa.Laranja, 10.1, 15,   30.90m,  44.90m,  23.90m),
            new FaixaDistancia(CorFaixa.Vermelha,15.1, 20,   40.90m,  59.90m,  31.90m),
            new FaixaDistancia(CorFaixa.Rosa,    20.1, 30,   60.90m,  91.90m,  49.90m),
            new FaixaDistancia(CorFaixa.Verde,   30.1, 40,   80.90m, 120.90m,  64.90m),
            new FaixaDistancia(CorFaixa.Roxa,    40.1, 50,  100.90m, 149.90m,  null)
        };
        public static FaixaDistancia ClassificarPorDistancia(double km, TipoVeiculo tipoVeiculo = TipoVeiculo.Carro)
        {
            if (tipoVeiculo == TipoVeiculo.Moto && km > DistanciaMaximaMotoKm)
                throw new InvalidOperationException(
                    $"Corridas de moto vão até {DistanciaMaximaMotoKm:0}km (distância informada: {km:0.#}km). Escolha carro pra essa viagem.");

            var faixa = Faixas.FirstOrDefault(f => f.Contem(km));
            return faixa ?? throw new InvalidOperationException($"Corridas acima de 50km não são permitidas nesta plataforma (distância informada: {km}km).");

        }

        public static FaixaDistancia ObterPorCor(CorFaixa cor) => Faixas.First(f => f.Cor == cor);

        // Exposto só como leitura — usado pra montar o catálogo de pacotes disponíveis pra compra.
        public static IReadOnlyList<FaixaDistancia> ListarTodas() => Faixas.AsReadOnly();
    }
}
