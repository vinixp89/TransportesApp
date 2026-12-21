using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

namespace TransportesApp.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ConfigController : ControllerBase
    {
        private readonly IConfiguration _configuration;

        public ConfigController(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        // Feature flag remota pro app Motorista: a tela de saldo/saque (recurso financeiro) só fica
        // visível quando isso vier true. Existe porque o Google Play exige conta tipo Organização
        // pra apps com recursos financeiros (ver Financial Features Declaration) — enquanto essa
        // verificação não sai, publicamos o app sem esse pedaço, e liberamos depois trocando só a
        // variável de ambiente no servidor (Features__CarteiraMotoristaLiberada), sem precisar de
        // novo build nem passar pela análise da loja de novo. Público de propósito, é só um booleano.
        [AllowAnonymous]
        [HttpGet("app")]
        public IActionResult App()
        {
            var valorConfig = _configuration["Features:CarteiraMotoristaLiberada"];
            var carteiraMotoristaLiberada = bool.TryParse(valorConfig, out var liberada) && liberada;

            // Versão mais recente de cada app já liberada na Play Store (versionCode, o número que o
            // EAS mostra no build) — os apps comparam com a versão instalada e mostram o pop-up
            // "Nova versão disponível" quando a deles é menor. 0 (padrão, variável ausente) = nunca
            // mostrar. Pra avisar de uma versão nova: depois que ela estiver liberada no Google Play,
            // trocar APP_CLIENTE_VERSAO_ATUAL / APP_MOTORISTA_VERSAO_ATUAL no .env do servidor e
            // reiniciar a API (docker compose up -d api) — sem novo build.
            var clienteVersaoAtual = int.TryParse(_configuration["Apps:ClienteVersaoAtual"], out var vCliente) ? vCliente : 0;
            var motoristaVersaoAtual = int.TryParse(_configuration["Apps:MotoristaVersaoAtual"], out var vMotorista) ? vMotorista : 0;

            return Ok(new { carteiraMotoristaLiberada, clienteVersaoAtual, motoristaVersaoAtual });
        }

        // Texto dos termos de uso/contrato exibido na tela de aceite do cadastro. Cada app pede o seu
        // perfil (?perfil=cliente ou ?perfil=motorista); sem o parâmetro (apps antigos já publicados)
        // devolve um texto único com as regras dos dois lados. "versao" existe pra permitir, no
        // futuro, detectar quando o texto mudou e pedir um novo aceite (ainda não implementado —
        // Cliente/Motorista só guardam TermosAceitos/DataAceiteTermos, sem qual versão foi aceita).
        // Recomenda-se revisão por advogado antes de tratar como definitivo.
        [AllowAnonymous]
        [HttpGet("termos")]
        public IActionResult Termos([FromQuery] string? perfil = null)
        {
            var p = perfil?.Trim().ToLowerInvariant();

            var secoes = new List<(string Titulo, string Corpo)>();
            secoes.Add(("SOBRE A PLATAFORMA", SecaoSobre));
            secoes.Add(("CADASTRO E CONTA", SecaoCadastro));

            if (p != "motorista")
            {
                secoes.Add(("PEDIDOS, PREÇOS E PAGAMENTO (CLIENTE)", SecaoClientePedidos));
                secoes.Add(("CANCELAMENTO E REEMBOLSO (CLIENTE)", SecaoClienteCancelamento));
                secoes.Add(("ENTREGAS E MUDANÇAS (CLIENTE)", SecaoClienteEntregas));
                secoes.Add(("CONDUTA DO CLIENTE", SecaoClienteConduta));
            }

            if (p != "cliente")
            {
                secoes.Add(("REQUISITOS PARA SER MOTORISTA", SecaoMotoristaRequisitos));
                secoes.Add(("MODALIDADES E CHAMADAS (MOTORISTA)", SecaoMotoristaModalidades));
                secoes.Add(("NATUREZA DA RELAÇÃO (MOTORISTA)", SecaoMotoristaRelacao));
                secoes.Add(("REPASSE, CARTEIRA E SAQUES (MOTORISTA)", SecaoMotoristaRepasse));
                secoes.Add(("CONDUTA E SEGURANÇA DO MOTORISTA", SecaoMotoristaConduta));
            }

            secoes.Add(("LOCALIZAÇÃO, DADOS E PRIVACIDADE", p switch
            {
                "cliente" => SecaoPrivacidadeCliente,
                "motorista" => SecaoPrivacidadeMotorista,
                _ => SecaoPrivacidadeGeral
            }));
            secoes.Add(("SUSPENSÃO, EXCLUSÃO E ENCERRAMENTO", SecaoEncerramento));
            secoes.Add(("ALTERAÇÕES E SUPORTE", SecaoAlteracoes));

            var titulo = p switch
            {
                "cliente" => "TERMOS DE USO — CLIENTE — VAI NA BOA",
                "motorista" => "TERMOS DE USO E CONTRATO DE PARCERIA — MOTORISTA — VAI NA BOA",
                _ => "TERMOS DE USO E CONTRATO DE PRESTAÇÃO DE SERVIÇOS — VAI NA BOA"
            };

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(titulo);
            for (var i = 0; i < secoes.Count; i++)
            {
                sb.AppendLine();
                sb.AppendLine($"{i + 1}. {secoes[i].Titulo}");
                sb.AppendLine(secoes[i].Corpo.Trim());
            }
            sb.AppendLine();
            sb.AppendLine("Ao aceitar, você declara que leu e concorda com as condições acima.");

            return Ok(new { versao = "2026-12", texto = sb.ToString() });
        }

        private const string SecaoSobre = """
            O Vai na Boa é uma plataforma de tecnologia que conecta clientes a motoristas parceiros independentes para corridas de passageiros (categorias Normal, Executivo e Moto) e para entregas e mudanças (moto, carro, furgão, caminhão 3/4 e caminhão truck).
            O Vai na Boa não é empresa de transporte e não executa o serviço: atua como intermediário tecnológico, cuidando do pedido, do pagamento e da comunicação entre cliente e motorista.
            """;

        private const string SecaoCadastro = """
            - Você declara ser maior de 18 anos e que os dados, documentos e fotos enviados são verdadeiros, completos e atualizados.
            - A conta é pessoal e intransferível. Você é responsável pela guarda da sua senha e por tudo que for feito com a sua conta.
            - Podemos exigir a confirmação do telefone por SMS, selfie e outras verificações de segurança antes de liberar o uso do aplicativo.
            """;

        private const string SecaoClientePedidos = """
            - O valor é um preço fixo por faixa de distância (corridas de até 50 km), exibido no aplicativo antes de você confirmar, sem tarifa dinâmica. Para entregas e mudanças o preço também depende da classe do veículo escolhido.
            - O pagamento é feito antecipadamente, por Pix, cartão ou boleto, por meio do Mercado Pago. O pedido só é liberado para os motoristas depois da confirmação do pagamento.
            - Pacotes de corridas e planos de assinatura seguem a descrição, os valores e as condições mostrados no aplicativo no momento da contratação.
            - Ao iniciar o serviço, informe ao motorista o código de confirmação exibido no seu aplicativo. Não passe esse código a terceiros.
            - Os valores podem ser alterados a qualquer momento para novos pedidos; pedidos já pagos mantêm o valor contratado.
            """;

        private const string SecaoClienteCancelamento = """
            - Se nenhum motorista aceitar o pedido dentro do prazo (5 minutos nas corridas Executivo e 15 minutos nas entregas e mudanças), o pedido é cancelado e o valor pago é devolvido integralmente.
            - Nos demais casos, o cancelamento e o eventual reembolso seguem as regras exibidas no aplicativo no momento do pedido.
            """;

        private const string SecaoClienteEntregas = """
            - Você é responsável por escolher a categoria correta de veículo (moto, carro, furgão, caminhão 3/4 ou caminhão truck), compatível com o peso e o volume da carga.
            - Informe a descrição, a quantidade de caixas e o peso estimado da carga de forma verdadeira. Se a carga for diferente da informada, o motorista pode recusar ou interromper o serviço.
            - Se precisar de ajudante para carregar e descarregar, marque essa opção ao pedir: o valor da entrega ou mudança sobe 50%. Sem a opção marcada, o motorista não é obrigado a carregar ou descarregar a carga.
            - É proibido transportar itens ilícitos, armas, munições, drogas, explosivos, inflamáveis e quaisquer materiais perigosos ou que dependam de autorização especial.
            - Embalagem adequada e a presença de alguém na retirada e na entrega são de responsabilidade do cliente.
            """;

        private const string SecaoClienteConduta = """
            - Informe endereços corretos, trate motoristas com respeito e não utilize o serviço para fins ilegais.
            - Danos causados ao veículo ou comportamento abusivo podem levar à suspensão ou exclusão da conta e à responsabilização do cliente.
            - Após o serviço, você pode avaliar o motorista. Avaliações devem ser honestas e respeitosas.
            """;

        private const string SecaoMotoristaRequisitos = """
            - Ser maior de 18 anos, ter CNH válida (para moto, categoria A com a observação EAR) e documentação do veículo em dia, incluindo licenciamento e seguro exigidos pela lei.
            - Corridas de passageiros: carro ou moto com até 10 anos de fabricação. Categoria Executivo: carro sedan médio ou SUV com até 3 anos, mediante assinatura. Entregas e mudanças: qualquer modelo e ano, desde que o veículo seja compatível com a classe escolhida (moto, carro, furgão, caminhão 3/4 ou caminhão truck).
            - Quem opta por corridas e entregas ao mesmo tempo segue a regra de idade das corridas, e o veículo deve ser carro ou moto.
            - Enviar fotos verdadeiras (selfie, veículo e placa; e CNH para moto) e aceitar as regras específicas para moto, quando for o caso. Podemos pedir nova verificação a qualquer momento.
            """;

        private const string SecaoMotoristaModalidades = """
            - No cadastro você escolhe atuar com corridas, com entregas ou com os dois. Você só recebe e pode aceitar chamadas da modalidade escolhida e do tipo de veículo cadastrado; quem atua só com corridas não recebe chamadas de entrega.
            - Chamadas de entrega são avisadas por notificação aos motoristas online que estejam a até 5 km do local de retirada.
            - Mantenha o aplicativo com a localização ativa enquanto estiver online. Você é livre para aceitar ou recusar chamadas.
            """;

        private const string SecaoMotoristaRelacao = """
            - Você atua como prestador de serviço autônomo, sem vínculo empregatício, de sociedade ou de exclusividade com o Vai na Boa, e define seus próprios dias e horários.
            - Combustível, manutenção, seguro, multas, taxas do veículo e tributos decorrentes da sua atividade são de sua responsabilidade.
            """;

        private const string SecaoMotoristaRepasse = """
            - O valor pago pelo cliente é repassado a você descontada a comissão da plataforma. Em regra você recebe 85% do valor do serviço; em corridas Executivo aceitas em até 1 minuto o repasse pode ser de 90%. O percentual aplicável é mostrado no aplicativo.
            - O valor é creditado na sua carteira depois da finalização do serviço. Os saques são solicitados no aplicativo, conforme os prazos e regras exibidos nele.
            - Bônus e promoções seguem as regras divulgadas no aplicativo e podem ser alterados ou encerrados.
            """;

        private const string SecaoMotoristaConduta = """
            - Dirija conforme a legislação de trânsito, trate clientes com respeito e conduza a carga com cuidado.
            - Confirme o código do cliente antes de iniciar e finalize o serviço apenas no destino.
            - É proibido cobrar valores por fora do aplicativo, combinar pagamentos fora da plataforma ou cancelar pedidos de forma abusiva.
            - Descumprimentos podem resultar em suspensão temporária ou exclusão da conta.
            """;

        private const string SecaoPrivacidadeCliente = """
            - Usamos a localização do seu celular para preencher a origem, calcular a rota e acompanhar o seu pedido, além de notificações e dos dados do seu cadastro para operar o serviço, garantir a segurança e prevenir fraudes.
            - Compartilhamos com o motorista que atender o seu pedido apenas o necessário para o serviço, como os endereços de origem e destino e, nas entregas, a descrição da carga. Seus documentos e dados de pagamento não são compartilhados com o motorista.
            - O tratamento de dados pessoais segue a Lei Geral de Proteção de Dados e a Política de Privacidade, disponível em vainaboamobilidade.com.br/privacidade.
            - Dados de pagamento e o histórico financeiro das transações são mantidos pelo prazo exigido em lei.
            """;

        private const string SecaoPrivacidadeMotorista = """
            - Usamos a localização do seu celular enquanto você estiver online, para enviar chamadas próximas, acompanhar o serviço em andamento e garantir a segurança, além de notificações e dos dados do seu cadastro.
            - Seus documentos, selfie e fotos do veículo são usados para verificar a sua identidade e o seu veículo e para prevenir fraudes. O cliente do seu serviço vê apenas o necessário, como seu nome, foto, avaliação, modelo e placa do veículo, sem acesso ao seu CPF, CNH ou telefone.
            - O tratamento de dados pessoais segue a Lei Geral de Proteção de Dados e a Política de Privacidade, disponível em vainaboamobilidade.com.br/privacidade.
            - Os dados financeiros (repasses, carteira e saques) são mantidos pelo prazo exigido em lei.
            """;

        // Versão única pros apps antigos já publicados, que não informam o perfil.
        private const string SecaoPrivacidadeGeral = """
            - Usamos a localização do celular (do cliente, para origem e rota; do motorista, enquanto estiver online), notificações e os dados do cadastro para operar o serviço, garantir a segurança e prevenir fraudes.
            - O tratamento de dados pessoais segue a Lei Geral de Proteção de Dados e a Política de Privacidade, disponível em vainaboamobilidade.com.br/privacidade.
            - Dados de pagamento e o histórico financeiro das transações são mantidos pelo prazo exigido em lei.
            """;

        private const string SecaoEncerramento = """
            - Podemos suspender ou excluir contas em caso de informações falsas, fraude, uso indevido da plataforma ou descumprimento destes termos.
            - Você pode excluir sua conta a qualquer momento em "Configurações da conta" no aplicativo. Os dados pessoais são anonimizados, e o histórico financeiro é preservado por obrigação legal.
            """;

        private const string SecaoAlteracoes = """
            - Estes termos podem ser atualizados. Mudanças relevantes serão comunicadas dentro do aplicativo e o uso continuado indica concordância com a versão atualizada.
            - Em caso de dúvida ou problema, fale com o suporte pelo próprio aplicativo.
            """;
    }
}
