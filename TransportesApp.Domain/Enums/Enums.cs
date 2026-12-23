namespace TransportesApp.Domain.Enums
{
    // Por onde o código de "esqueci minha senha" é enviado.
    public enum CanalRedefinicaoSenha
    {
        Email,
        Sms
    }

    public enum  TipoUsuario
    {
     
        Cliente,
        Motorista


    }

    public enum CorFaixa
    {
        Azul,
        Amarela,
        Laranja,
        Vermelha,
        Rosa,
        Verde,
        Roxa

    }

    // Normal em primeiro (valor 0) pelo mesmo motivo dos outros enums acima: é o padrão seguro pro
    // Swagger preencher sozinho, e é a categoria que já existe hoje. Executivo é a categoria premium —
    // veículo até 3 anos, sedan médio ou SUV (autodeclarado pelo motorista ao assinar, ver
    // AssinaturaMotoristaExecutivo) — com preço mais alto por faixa (ver FaixaDistancia.PrecoAvulsoExecutivo).
    public enum CategoriaCorrida
    {
        Normal,
        Executivo
    }

    // Carro em primeiro (valor 0): motoristas, corridas e pacotes que já existiam antes da moto são
    // todos de carro, então o default do banco e do JSON (campo ausente) preserva o comportamento
    // de antes — inclusive pra versões antigas dos apps, que não mandam esse campo. Moto só pode
    // ser da categoria Normal (Executivo é só de carro), só vai até FaixaDistancia.DistanciaMaximaMotoKm
    // e só é atendida por motorista de moto (e vice-versa) — ver CorridaService.
    public enum TipoVeiculo
    {
        Carro,
        Moto
    }

    // O que o motorista faz na plataforma: só transporte de pessoas (Corridas — valor 0, o que todo
    // motorista já cadastrado era antes das entregas existirem), só Entregas/mudanças, ou Ambos. Quem faz
    // Corridas (sozinho ou com Ambos) segue as regras do transporte por aplicativo (veículo com até
    // Motorista.IdadeMaximaVeiculoAnos); quem só faz Entregas pode ter qualquer modelo e ano.
    public enum ModalidadeMotorista
    {
        Corridas,
        Entregas,
        Ambos
    }

    // Corrida de passageiro (padrão, valor 0 — tudo que existia antes) ou entrega/mudança de carga (ver
    // Corrida.CriarEntrega). Entrega usa o mesmo fluxo da corrida (pagamento, aceite, código de
    // confirmação, finalização, chat, avaliação), só com outra tabela de preços e outro filtro de quem
    // pode aceitar.
    public enum TipoServico
    {
        Passageiro,
        Entrega
    }

    // Veículo usado numa entrega/mudança, do menor pro maior — o pedido do cliente escolhe uma dessas
    // classes e só motorista de entregas com exatamente esse veículo recebe a chamada (ver
    // Motorista.VeiculoEntrega e TabelaEntrega pros preços).
    public enum CategoriaEntrega
    {
        Moto,
        CarroPequeno,
        Furgao,
        Caminhao34,
        CaminhaoTruck
    }

    public enum StatusCorrida
    {

        Solicitada,
        Confirmada,
        MotoristaACaminho,
        EmAndamento,
        Finalizada,
        Cancelada,

        // Adicionado depois (por isso fica por último, valor 6, e não mexe nos valores já gravados no
        // banco) — corrida avulsa nasce nesse status (em vez de Solicitada direto) enquanto aguarda a
        // confirmação do pagamento via Mercado Pago (ver CorridaService.IniciarCorridaAvulsaAsync e
        // PagamentoService). Só vira Solicitada (visível pros motoristas) depois que o pagamento for
        // aprovado. Pacote e BeneficioPlano continuam pulando direto pra Solicitada, sem passar por aqui.
        AguardandoPagamento

    }

    public enum StatusMotorista
    {
        Offline,
        Disponivel,
        EmCorrida


    }

    // Situação disciplinar da conta do motorista (independente de StatusMotorista, que é só
    // online/offline/em corrida) — ver Motorista.Suspender/Banir, usada pelo Admin quando o
    // motorista viola algum termo do app.
    public enum StatusContaMotorista
    {
        Ativa,
        Suspensa,
        Banida
    }

    // Avulsa é o valor 0 (padrão) de propósito: o Swagger sempre preenche o exemplo da requisição
    // com o primeiro valor do enum e um Guid de exemplo em PacoteCorridasId. Se Pacote fosse o padrão,
    // qualquer corrida criada sem mexer nesses campos cairia num pacote inexistente e dava erro.
    // Com Avulsa em primeiro, deixar os campos como vieram = corrida avulsa (paga por corrida), sem exigir pacote.
    // BeneficioPlano foi adicionado depois (por isso fica por último, valor 2, e não mexe nos valores
    // já gravados no banco) — é a corrida grátis mensal de planos como Premium/Diamante, ver
    // PlanoAssinatura.CorGratisPorMes e AssinaturaPlano.
    public enum TipoConsumo
    {
        Avulsa,
        Pacote,
        BeneficioPlano

    }

    // Estorno foi adicionado depois (por isso fica por último, valor 2, e não mexe nos valores já
    // gravados no banco) — lançamento de devolução de saldo quando uma corrida avulsa é cancelada
    // com direito a reembolso (ver Corrida.Cancelar e CorridaService.ReverterConsumoAsync).
    public enum TipoTransacaoCarteira
    {
        Recarga,
        Debito,
        Estorno
    }

    // Básico em primeiro (valor 0) pelo mesmo motivo de TipoConsumo.Avulsa: é o padrão seguro pro
    // Swagger preencher sozinho, e representa "sem assinatura paga" de qualquer forma. Diamante foi
    // adicionado depois, por isso fica por último (valor 3) — não muda os valores já gravados no banco.
    public enum TipoPlano
    {
        Basico,
        Plus,
        Premium,
        Diamante
    }

    // PendentePagamento é o valor 0 (padrão) de propósito, igual os outros enums acima: uma assinatura
    // recém-criada some sempre nesse estado até o gateway confirmar o pagamento — ver AssinaturaPlano.
    //
    // AguardandoAprovacao e NegadaAdmin são exclusivos da AssinaturaMotoristaExecutivo (revisão manual
    // da placa/foto do carro antes de criar a cobrança no gateway — ver
    // AssinaturaMotoristaExecutivoService.AprovarAsync/NegarAsync); a AssinaturaPlano do Cliente nunca
    // produz esses dois valores.
    public enum StatusAssinatura
    {
        PendentePagamento,
        Ativa,
        PagamentoRecusado,
        Cancelada,
        AguardandoAprovacao,
        NegadaAdmin
    }

    // A quem um Pagamento se refere — AssinaturaPlano, RecargaCarteira, AssinaturaMotoristaExecutivo e
    // (desde a remoção da carteira digital do Cliente) Corrida "escutam" a confirmação (ver
    // PagamentoService.AplicarEfeitoColateralAsync). RecargaCarteira foi adicionado depois (por isso
    // fica por último na ordem histórica, valor 3, e não mexe nos valores já gravados no banco) — fica
    // sem uso pelo app Cliente hoje (a tela de carteira foi removida, ver CorridaService), mas o
    // backend continua existindo. AssinaturaMotoristaExecutivo foi adicionado depois (valor 4, mesmo
    // motivo). Corrida (valor 2) já existia reservado aqui desde antes, sem uso — corrida avulsa passou
    // a usá-lo quando a carteira saiu do fluxo de pagamento de corrida (ver
    // CorridaService.IniciarCorridaAvulsaAsync).
    public enum TipoReferenciaPagamento
    {
        AssinaturaPlano,
        PacoteCorridas,
        Corrida,
        RecargaCarteira,
        AssinaturaMotoristaExecutivo
    }

    // Status Aprovado/Recusado/Cancelado/EmProcessamento mapeados a partir do "status" que o gateway
    // (Mercado Pago) devolve — ver MercadoPagoGateway.MapearStatus. Pendente é o valor 0 (padrão): um
    // Pagamento nasce sempre pendente, antes até de a preference ser criada no gateway.
    public enum StatusPagamento
    {
        Pendente,
        EmProcessamento,
        Aprovado,
        Recusado,
        Cancelado,
        Estornado
    }

    // Geral em primeiro (valor 0) pelo mesmo motivo dos outros enums acima. CorridaDoada é usado por
    // DoacaoService.DoarAsync pra avisar quem recebeu a corrida de presente (ver Notificacao).
    public enum TipoNotificacao
    {
        Geral,
        CorridaDoada
    }

    // Espelha TipoTransacaoCarteira, mas pro lado do motorista: CreditoCorrida é lançado automaticamente
    // quando uma corrida é finalizada (ver CorridaService.FinalizarAsync), DebitoSaque quando ele pede
    // um saque (ver CarteiraMotoristaService.SolicitarSaqueAsync) e EstornoSaque se esse saque for
    // rejeitado pelo Admin (devolve o valor debitado de volta pro saldo).
    public enum TipoTransacaoCarteiraMotorista
    {
        CreditoCorrida,
        DebitoSaque,
        EstornoSaque,
        // Último (valor 3) pra não mexer nos valores já gravados no banco — crédito avulso de
        // promoção pro motorista (ver BonusMotoristaService).
        BonusPromocao
    }

    // Como o motorista quer receber o saque — ver SolicitacaoSaque.
    public enum TipoSaque
    {
        Pix,
        TransferenciaBancaria
    }

    // Pendente é o valor 0 (padrão), igual os outros enums de status acima: toda solicitação nasce
    // pendente até o Admin processar o pagamento manualmente (não tem integração com gateway pra
    // saque, só pra cobrança — ver comentário em SolicitacaoSaque).
    public enum StatusSolicitacaoSaque
    {
        Pendente,
        Concluida,
        Rejeitada
    }

    // Momento em que a selfie de verificação facial foi tirada — ver VerificacaoFacial. Sempre em
    // dupla por corrida (uma no início, outra no fim), mas nunca bloqueante: é auditoria, não trava
    // a viagem se não bater ou se o serviço de comparação falhar.
    public enum MomentoVerificacaoFacial
    {
        Inicio,
        Fim
    }

    // Lancamento é a promoção original (10 vagas, faixa Amarela, sem data de início — ver
    // PromocaoLancamentoService). Faixa100Outubro2026 foi adicionada depois (por isso fica por
    // último, valor 1, e não mexe nos valores já gravados no banco): 100 vagas, faixa Azul, só
    // conta cadastros feitos a partir de 01/10/2026. Cada campanha tem sua própria contagem de
    // vagas (ver PromocaoLancamentoRepository).
    public enum CampanhaPromocional
    {
        Lancamento,
        Faixa100Outubro2026
    }
}
