using TransportesApp.Domain.Enums;

namespace TransportesApp.Application.DTOs
{
    public record CriarMotoristaRequest(
        string Nome,
        string Cnh,
        string Cpf,
        string Telefone,
        string PlacaVeiculo,
        string ModeloVeiculo,
        int AnoVeiculo,
        string Logradouro,
        string Numero,
        string Bairro,
        string Cidade,
        string Estado,
        string? Complemento = null,
        double? Latitude = null,
        double? Longitude = null,
        // Ausente (app antigo) = Carro.
        TipoVeiculo TipoVeiculo = TipoVeiculo.Carro,
        // Declaração de CNH categoria A com EAR — obrigatória pra moto (ver Motorista).
        bool CnhCategoriaAEar = false,
        // O que o motorista faz: corridas (padrão, app antigo), entregas ou os dois — e o veículo
        // que usa nas entregas (obrigatório quando faz entregas). Ver Motorista.ValidarModalidade.
        ModalidadeMotorista Modalidade = ModalidadeMotorista.Corridas,
        CategoriaEntrega? VeiculoEntrega = null
    );

    // Declaração de CNH A/EAR + aceite das regras da moto (POST /Motoristas/regras-moto) — as duas
    // precisam vir true.
    public record AceitarRegrasMotoRequest(bool CnhCategoriaAEar, bool AceitoRegras);

    public record MotoristaResponse(
        Guid Id,
        Guid UsuarioId,
        string Nome,
        string Cnh,
        string Cpf,
        string Telefone,
        string PlacaVeiculo,
        string ModeloVeiculo,
        int? AnoVeiculo,
        double AvaliacaoMeida,
        DateTime DataCadastro,
        EnderecoResponse Endereco,
        StatusMotorista Status,
        double? LatitudeAtual,
        double? LongitudeAtual,
        bool FotosEnviadas,
        bool TemFotoSelfie,
        bool TemFotoVeiculo,
        bool TemFotoPlaca,
        bool TelefoneVerificado,
        bool TermosAceitos,
        StatusContaMotorista StatusConta,
        DateTime? BloqueadoAte,
        string? MotivoBloqueio,
        TipoVeiculo TipoVeiculo = TipoVeiculo.Carro,
        bool TemFotoCnh = false,
        bool CnhCategoriaAEar = false,
        bool RegrasMotoAceitas = false,
        // Sem nenhuma pendência de fotos/documentos (ver Motorista.CadastroCompleto) — o app trava
        // na tela de pendências enquanto for false.
        bool CadastroCompleto = true,
        ModalidadeMotorista Modalidade = ModalidadeMotorista.Corridas,
        CategoriaEntrega? VeiculoEntrega = null
    );

    // Edição manual pelo Admin (ver AdminMotoristasPage) — mesmos campos de CriarMotoristaRequest,
    // mas AnoVeiculo é opcional aqui (o motorista pode ter sido cadastrado antes dessa exigência
    // existir, e o Admin não deveria ser obrigado a preencher um valor que não tem como confirmar).
    public record AtualizarMotoristaRequest(
        string Nome,
        string Cnh,
        string Cpf,
        string Telefone,
        string PlacaVeiculo,
        string ModeloVeiculo,
        int? AnoVeiculo,
        string Logradouro,
        string Numero,
        string Bairro,
        string Cidade,
        string Estado,
        string? Complemento = null,
        double? Latitude = null,
        double? Longitude = null,
        // null = não mexe (o formulário antigo do Admin não manda esse campo). Serve pra corrigir
        // quem se cadastrou como carro mas dirige moto, ou o contrário.
        TipoVeiculo? TipoVeiculo = null,
        // null = não mexe. Modalidade (corridas/entregas/ambos) e veículo de entrega do motorista.
        ModalidadeMotorista? Modalidade = null,
        CategoriaEntrega? VeiculoEntrega = null
    );

    // Dias null = suspensão por tempo indeterminado ("definitivamente"); com valor, a conta volta a
    // funcionar sozinha depois desses dias (ver MotoristaService.VerificarBloqueioAsync).
    public record SuspenderMotoristaRequest(string Motivo, int? Dias);

    public record BanirMotoristaRequest(string Motivo);

    // Dados do motorista que o CLIENTE pode ver enquanto está com uma corrida em andamento com ele —
    // deliberadamente sem CPF/CNH/telefone (ver CorridasController.ObterMotoristaDaCorrida). A foto
    // em si não vem aqui (é binário) — TemFoto só indica se dá pra chamar o endpoint que a serve.
    public record MotoristaDaCorridaResponse(
        string Nome,
        string PlacaVeiculo,
        string ModeloVeiculo,
        double AvaliacaoMedia,
        bool TemFoto
    );

    // Versão enxuta, sem CPF/CNH, pra um cliente ver motoristas disponíveis sem expor dados sensíveis de outra pessoa.
    public record MotoristaDisponivelResponse(
        Guid Id,
        string PlacaVeiculo,
        string ModeloVeiculo,
        double AvaliacaoMedia,
        double? LatitudeAtual,
        double? LongitudeAtual,
        double? DistanciaKm
    );

    public record AtualizarLocalizacaoRequest(double Latitude, double Longitude);
}
