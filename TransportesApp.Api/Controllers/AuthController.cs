using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using TransportesApp.Application.DTOs;
using TransportesApp.Application.Email;
using TransportesApp.Application.Services;
using TransportesApp.Domain.Entities;
using TransportesApp.Domain.Enums;
using TransportesApp.Domain.Interfaces;

namespace TransportesApp.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly UserManager<Usuario> _userManager;
        private readonly IConfiguration _configuration;
        private readonly ClienteService _clienteService;
        private readonly MotoristaService _motoristaService;
        private readonly IEmailService _emailService;
        private readonly IMemoryCache _cache;
        private readonly ILogger<AuthController> _logger;
        private readonly PromocaoLancamentoService _promocaoLancamentoService;
        private readonly BonusMotoristaService _bonusMotoristaService;
        private readonly VerificacaoSmsService _verificacaoSmsService;

        // Código de redefinição de senha (6 dígitos) guardado em memória por 15 min, junto com o
        // token de verdade do Identity que ele representa — não precisa de tabela nova no banco
        // pra algo tão efêmero, e o app roda numa instância só (sem load balancer).
        private static readonly MemoryCacheEntryOptions CodigoRedefinicaoOptions = new()
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(15)
        };

        public AuthController(
            UserManager<Usuario> userManager,
            IConfiguration configuration,
            ClienteService clienteService,
            MotoristaService motoristaService,
            IEmailService emailService,
            IMemoryCache cache,
            ILogger<AuthController> logger,
            PromocaoLancamentoService promocaoLancamentoService,
            BonusMotoristaService bonusMotoristaService,
            VerificacaoSmsService verificacaoSmsService)
        {
            _userManager = userManager;
            _configuration = configuration;
            _clienteService = clienteService;
            _motoristaService = motoristaService;
            _emailService = emailService;
            _cache = cache;
            _logger = logger;
            _promocaoLancamentoService = promocaoLancamentoService;
            _bonusMotoristaService = bonusMotoristaService;
            _verificacaoSmsService = verificacaoSmsService;
        }

        [HttpPost("registrar-cliente")]
        public Task<IActionResult> RegistrarCliente([FromBody] RegistrarClienteRequest request)
            => RegistrarAsync(
                request.Email,
                request.Senha,
                TipoUsuario.Cliente,
                request.Cliente,
                async (dados, usuarioId, email) =>
                {
                    var cliente = await _clienteService.CriarAsync(dados, usuarioId, email);

                    // Promoção de lançamento (ver PromocaoLancamentoService) — nunca deve travar o
                    // cadastro em si, mesmo padrão defensivo do e-mail de boas-vindas logo abaixo.
                    try
                    {
                        await _promocaoLancamentoService.ConcederSeElegivelAsync(cliente.Id);
                        await _promocaoLancamentoService.ConcederOutubroSeElegivelAsync(cliente.Id);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Falha ao conceder promoção de lançamento pro cliente {ClienteId}", cliente.Id);
                    }
                },
                dados => EmailTemplates.BoasVindasCliente(dados.Nome));

        [HttpPost("registrar-motorista")]
        public Task<IActionResult> RegistrarMotorista([FromBody] RegistrarMotoristaRequest request)
            => RegistrarAsync(
                request.Email,
                request.Senha,
                TipoUsuario.Motorista,
                request.Motorista,
                async (dados, usuarioId, email) =>
                {
                    var motorista = await _motoristaService.CriarAsync(dados, usuarioId);

                    // Bônus de boas-vindas (ver BonusMotoristaService) — nunca deve travar o cadastro
                    // em si, mesmo padrão defensivo da promoção de cliente acima.
                    try
                    {
                        await _bonusMotoristaService.ReservarAsync(motorista.Id);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Falha ao reservar bônus de boas-vindas pro motorista {MotoristaId}", motorista.Id);
                    }
                },
                _ => EmailTemplates.BoasVindasMotorista());

        private async Task<IActionResult> RegistrarAsync<TDadosPerfil>(
            string email,
            string senha,
            TipoUsuario tipo,
            TDadosPerfil dadosPerfil,
            Func<TDadosPerfil, Guid, string, Task> criarPerfilAsync,
            Func<TDadosPerfil, EmailMensagem> montarEmailBoasVindas)
        {
            var usuario = new Usuario
            {
                UserName = email,
                Email = email
            };

            var resultado = await _userManager.CreateAsync(usuario, senha);

            if (!resultado.Succeeded)
                return BadRequest(resultado.Errors.Select(e => e.Description));

            await _userManager.AddToRoleAsync(usuario, tipo.ToString());

            try
            {
                await criarPerfilAsync(dadosPerfil, usuario.Id, email);
            }
            catch (ArgumentException ex)
            {
                // Perfil inválido: desfaz o usuário criado pra não deixar um cadastro pela metade.
                await _userManager.DeleteAsync(usuario);
                return BadRequest(new { mensagem = ex.Message });
            }
            catch (DbUpdateException ex) when (EhViolacaoDeIndiceUnico(ex))
            {
                // CPF ou telefone já usado em outra conta (ver índices únicos em
                // ClienteConfigurations/MotoristaConfiguration) — mesma limpeza do ArgumentException
                // acima, pra não deixar um usuário Identity órfão sem perfil.
                await _userManager.DeleteAsync(usuario);
                return BadRequest(new { mensagem = MensagemViolacaoDeIndiceUnico(ex) });
            }
            catch (Exception ex)
            {
                // Qualquer outra falha inesperada (timeout de rede, erro de infra etc.) — mesma
                // limpeza de cima. Sem isso, uma falha não prevista aqui deixava o usuário Identity
                // criado sem perfil, bloqueando pra sempre o e-mail/telefone numa tentativa futura
                // (ver LimpezaCadastrosOrfaosService, que existe como rede de segurança pros casos em
                // que nem essa limpeza na hora rodou, ex: o processo caiu no meio da requisição).
                await _userManager.DeleteAsync(usuario);
                _logger.LogError(ex, "Falha inesperada ao criar perfil de {Tipo} pro usuário {UsuarioId}", tipo, usuario.Id);
                return StatusCode(500, new { mensagem = "Não foi possível completar o cadastro. Tente novamente." });
            }

            try
            {
                var mensagem = montarEmailBoasVindas(dadosPerfil);
                await _emailService.EnviarAsync(usuario.Email!, mensagem.Assunto, mensagem.CorpoHtml);
            }
            catch (Exception ex)
            {
                // Falha no envio do e-mail não deve impedir o cadastro.
                _logger.LogWarning(ex, "Falha ao enviar e-mail de boas-vindas para {Email}", usuario.Email);
            }

            var token = await GerarTokenAsync(usuario);

            return Ok(token);
        }

        // Envia (ou reenvia) o código de verificação por SMS pro telefone que já está no cadastro —
        // funciona tanto pra Cliente quanto pra Motorista, a role no token decide qual (ver
        // VerificacaoSmsService). Chamado pela tela de confirmação de SMS logo depois do cadastro.
        [HttpPost("enviar-codigo-sms")]
        [Authorize(Roles = "Cliente,Motorista")]
        public async Task<IActionResult> EnviarCodigoSms()
        {
            var usuarioId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? User.FindFirstValue("sub")!);
            var tipo = User.IsInRole("Cliente") ? TipoUsuario.Cliente : TipoUsuario.Motorista;

            try
            {
                await _verificacaoSmsService.EnviarCodigoAsync(tipo, usuarioId);
                return Ok(new { mensagem = "Código enviado por SMS." });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { mensagem = ex.Message });
            }
        }

        [HttpPost("confirmar-sms")]
        [Authorize(Roles = "Cliente,Motorista")]
        public async Task<IActionResult> ConfirmarSms([FromBody] ConfirmarSmsRequest request)
        {
            var usuarioId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? User.FindFirstValue("sub")!);
            var tipo = User.IsInRole("Cliente") ? TipoUsuario.Cliente : TipoUsuario.Motorista;

            var confirmou = await _verificacaoSmsService.ConfirmarCodigoAsync(tipo, usuarioId, request.Codigo);

            if (!confirmou)
                return BadRequest(new { mensagem = "Código inválido ou expirado. Peça um novo." });

            return Ok(new { mensagem = "Telefone verificado com sucesso." });
        }

        // Registra o aceite dos termos de uso/contrato — funciona pros dois lados (ver
        // ClienteService.AceitarTermosAsync / MotoristaService.AceitarTermosAsync), chamado pela tela
        // dedicada de aceite no cadastro.
        [HttpPost("aceitar-termos")]
        [Authorize(Roles = "Cliente,Motorista")]
        public async Task<IActionResult> AceitarTermos()
        {
            var usuarioId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? User.FindFirstValue("sub")!);

            var resultado = User.IsInRole("Cliente")
                ? (object?)await _clienteService.AceitarTermosAsync(usuarioId)
                : await _motoristaService.AceitarTermosAsync(usuarioId);

            if (resultado is null)
                return BadRequest(new { mensagem = "Cadastro não encontrado pra essa conta." });

            return Ok(resultado);
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            var usuario = await _userManager.FindByEmailAsync(request.Email);

            if (usuario is null)
                return Unauthorized(new { mensagem = "Email ou senha inválidos" });

            var senhaValida = await _userManager.CheckPasswordAsync(usuario, request.Senha);

            if (!senhaValida)
                return Unauthorized(new { mensagem = "Email ou senha inválidos" });

            // Só tem efeito se essa conta for de um Motorista suspenso/excluído pelo Admin — pra
            // Cliente e Admin isso sempre volta "não bloqueado" (ver VerificarBloqueioAsync).
            var (bloqueado, mensagemBloqueio) = await _motoristaService.VerificarBloqueioAsync(usuario.Id);

            if (bloqueado)
                return Unauthorized(new { mensagem = mensagemBloqueio });

            var token = await GerarTokenAsync(usuario);

            return Ok(token);
        }

        // Máximo de códigos errados antes de invalidar o código pendente (6 dígitos dá 1 milhão de
        // combinações — sem teto, dava pra adivinhar por tentativa).
        private const int MaximoTentativasCodigoRedefinicao = 5;
        private static readonly TimeSpan IntervaloEntreEnviosRedefinicao = TimeSpan.FromSeconds(60);

        private static string ChaveRedefinicao(string email) => $"redefinir-senha:{email.ToLowerInvariant()}";
        private static string ChaveTentativas(string email) => $"redefinir-senha-tentativas:{email.ToLowerInvariant()}";
        private static string ChaveEnvio(string email) => $"redefinir-senha-envio:{email.ToLowerInvariant()}";

        // Sempre responde OK, exista o e-mail ou não — evita que alguém descubra quais e-mails
        // têm conta só tentando esse endpoint (enumeração de usuários). O código vai por e-mail ou por
        // SMS (pro telefone do cadastro), conforme o canal escolhido; um novo pedido só é aceito depois
        // de 60 segundos do anterior, pra ninguém usar isso pra encher a caixa (ou gastar SMS) de outra pessoa.
        [HttpPost("esqueci-senha")]
        public async Task<IActionResult> EsqueciSenha([FromBody] EsqueciSenhaRequest request)
        {
            const string respostaPadrao = "Se essa conta existir, enviamos um código de redefinição.";
            var email = request.Email.Trim();

            if (_cache.TryGetValue(ChaveEnvio(email), out _))
                return Ok(new { mensagem = respostaPadrao });

            _cache.Set(ChaveEnvio(email), true, IntervaloEntreEnviosRedefinicao);

            var usuario = await _userManager.FindByEmailAsync(email);

            if (usuario is not null)
            {
                var codigo = Random.Shared.Next(0, 1_000_000).ToString("D6");
                var tokenIdentity = await _userManager.GeneratePasswordResetTokenAsync(usuario);

                _cache.Set(ChaveRedefinicao(email), (codigo, tokenIdentity), CodigoRedefinicaoOptions);
                _cache.Remove(ChaveTentativas(email));

                try
                {
                    if (request.Canal == CanalRedefinicaoSenha.Sms)
                    {
                        await _verificacaoSmsService.EnviarCodigoRedefinicaoSenhaAsync(usuario.Id, codigo);
                    }
                    else
                    {
                        var mensagem = EmailTemplates.RedefinicaoSenha(codigo);
                        await _emailService.EnviarAsync(usuario.Email!, mensagem.Assunto, mensagem.CorpoHtml);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Falha ao enviar o código de redefinição de senha ({Canal}) para {Email}", request.Canal, usuario.Email);
                }
            }

            return Ok(new { mensagem = respostaPadrao });
        }

        // Confere o código (sem gastá-lo) pra tela de "nova senha" só abrir depois que ele estiver certo.
        // O código continua valendo até redefinir a senha — ver RedefinirSenha.
        [HttpPost("validar-codigo-redefinicao")]
        public IActionResult ValidarCodigoRedefinicao([FromBody] ValidarCodigoRedefinicaoRequest request)
        {
            var erro = ConferirCodigoRedefinicao(request.Email, request.Codigo, out _);

            if (erro is not null)
                return BadRequest(new { mensagem = erro });

            return Ok(new { mensagem = "Código confirmado." });
        }

        // Devolve null quando o código está certo (e o token do Identity em "pendente"); senão a
        // mensagem de erro. Conta as tentativas erradas e invalida o código ao passar do teto.
        private string? ConferirCodigoRedefinicao(string email, string codigo, out (string Codigo, string TokenIdentity) pendente)
        {
            const string codigoInvalido = "Código inválido ou expirado. Peça um novo.";

            if (!_cache.TryGetValue(ChaveRedefinicao(email), out pendente))
                return codigoInvalido;

            if (pendente.Codigo == codigo)
                return null;

            var tentativas = _cache.TryGetValue(ChaveTentativas(email), out int atual) ? atual + 1 : 1;

            if (tentativas >= MaximoTentativasCodigoRedefinicao)
            {
                _cache.Remove(ChaveRedefinicao(email));
                _cache.Remove(ChaveTentativas(email));
                return "Muitas tentativas erradas. Peça um novo código.";
            }

            _cache.Set(ChaveTentativas(email), tentativas, CodigoRedefinicaoOptions);
            return codigoInvalido;
        }

        [HttpPost("redefinir-senha")]
        public async Task<IActionResult> RedefinirSenha([FromBody] RedefinirSenhaRequest request)
        {
            var erro = ConferirCodigoRedefinicao(request.Email, request.Codigo, out var pendente);

            if (erro is not null)
                return BadRequest(new { mensagem = erro });

            var usuario = await _userManager.FindByEmailAsync(request.Email);

            if (usuario is null)
                return BadRequest(new { mensagem = "Código inválido ou expirado. Peça um novo." });

            var resultado = await _userManager.ResetPasswordAsync(usuario, pendente.TokenIdentity, request.NovaSenha);

            if (!resultado.Succeeded)
                return BadRequest(resultado.Errors.Select(e => e.Description));

            _cache.Remove(ChaveRedefinicao(request.Email));
            _cache.Remove(ChaveTentativas(request.Email));

            var token = await GerarTokenAsync(usuario);

            return Ok(token);
        }

        // Troca de senha estando logado (diferente do fluxo "esqueci minha senha" acima, que usa
        // código por e-mail) — exige confirmar a senha atual. Comum a Cliente e Motorista, mesma tela
        // de configurações da conta nos 2 apps.
        [Authorize(Roles = "Cliente,Motorista")]
        [HttpPost("trocar-senha")]
        public async Task<IActionResult> TrocarSenha([FromBody] TrocarSenhaRequest request)
        {
            var usuarioId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? User.FindFirstValue("sub")!);

            var usuario = await _userManager.FindByIdAsync(usuarioId.ToString());

            if (usuario is null)
                return NotFound();

            var resultado = await _userManager.ChangePasswordAsync(usuario, request.SenhaAtual, request.NovaSenha);

            if (!resultado.Succeeded)
                return BadRequest(resultado.Errors.Select(e => e.Description));

            return Ok(new { mensagem = "Senha alterada com sucesso." });
        }

        // Exclusão de conta a pedido do cliente (ver tela "Configurações da conta" no app). Anonimiza
        // os dados pessoais do Cliente (ver Cliente.Excluir) e bloqueia o login definitivamente — não
        // apaga a linha do Identity nem os dados financeiros/histórico de corridas (ficam retidos e
        // anonimizados, conforme a política de privacidade).
        [HttpPost("excluir-conta")]
        [Authorize(Roles = "Cliente")]
        public async Task<IActionResult> ExcluirConta()
        {
            var usuarioId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? User.FindFirstValue("sub")!);

            var usuario = await _userManager.FindByIdAsync(usuarioId.ToString());

            if (usuario is null)
                return NotFound();

            var excluiu = await _clienteService.ExcluirContaAsync(usuarioId);

            if (!excluiu)
                return BadRequest(new { mensagem = "Cadastro de cliente não encontrado pra essa conta." });

            await AnonimizarLoginAsync(usuario);

            return NoContent();
        }

        // Mesma ideia do ExcluirConta acima, só que pro lado do motorista (ver Motorista.Excluir) —
        // ver tela "Configurações da conta" no app Motorista.
        [HttpPost("excluir-conta-motorista")]
        [Authorize(Roles = "Motorista")]
        public async Task<IActionResult> ExcluirContaMotorista()
        {
            var usuarioId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? User.FindFirstValue("sub")!);

            var usuario = await _userManager.FindByIdAsync(usuarioId.ToString());

            if (usuario is null)
                return NotFound();

            var excluiu = await _motoristaService.ExcluirContaAsync(usuarioId);

            if (!excluiu)
                return BadRequest(new { mensagem = "Cadastro de motorista não encontrado pra essa conta." });

            await AnonimizarLoginAsync(usuario);

            return NoContent();
        }

        // Troca o e-mail/username por um valor anônimo e bloqueia o login definitivamente — comum às
        // duas exclusões de conta acima, já que o Identity (AspNetUsers) não sabe se é Cliente ou
        // Motorista.
        private async Task AnonimizarLoginAsync(Usuario usuario)
        {
            var emailAnonimo = $"excluido-{usuario.Id:N}@vainaboamobilidade.com.br";
            usuario.Email = emailAnonimo;
            usuario.UserName = emailAnonimo;
            usuario.EmailConfirmed = false;
            await _userManager.UpdateAsync(usuario);
            await _userManager.SetLockoutEnabledAsync(usuario, true);
            await _userManager.SetLockoutEndDateAsync(usuario, DateTimeOffset.MaxValue);
        }

        // SqlState 23505 = unique_violation no Postgres — é assim que a exceção chega quando um dos
        // índices únicos de CPF/Telefone (ver ClienteConfigurations/MotoristaConfiguration) barra a
        // inserção. Qualquer outro DbUpdateException segue sem tratamento especial (cai no handler
        // genérico de exceções).
        private static bool EhViolacaoDeIndiceUnico(DbUpdateException ex)
            => ex.InnerException is PostgresException { SqlState: "23505" };

        // Antes essa mensagem era genérica ("CPF ou telefone já cadastrado") e confundia quem via o
        // erro de novo depois de só ter corrigido um dos dois campos — agora identifica qual índice
        // único foi violado (pelo nome do índice, ver HasIndex em ClienteConfigurations/
        // MotoristaConfiguration) e avisa exatamente qual dado está duplicado.
        private static string MensagemViolacaoDeIndiceUnico(DbUpdateException ex)
        {
            var nomeIndice = (ex.InnerException as PostgresException)?.ConstraintName ?? "";

            if (nomeIndice.Contains("Telefone", StringComparison.OrdinalIgnoreCase))
                return "Esse telefone já está cadastrado em outra conta.";

            if (nomeIndice.Contains("Cpf", StringComparison.OrdinalIgnoreCase))
                return "Esse CPF já está cadastrado em outra conta.";

            return "CPF ou telefone já cadastrado em outra conta.";
        }

        private async Task<AuthResponse> GerarTokenAsync(Usuario usuario)
        {
            var jwtKey = _configuration["Jwt:Key"];
            var jwtIssuer = _configuration["Jwt:Issuer"];
            var jwtAudience = _configuration["Jwt:Audience"];

            // Sessão única: todo token novo derruba qualquer sessão anterior dessa conta (ver
            // Usuario.SessaoAtualId e Program.cs, JwtBearerEvents.OnTokenValidated).
            var sessaoId = Guid.NewGuid();
            usuario.SessaoAtualId = sessaoId;
            usuario.UltimoAcessoEm = DateTime.UtcNow;
            await _userManager.UpdateAsync(usuario);

            var claims = new List<Claim>
            {
                new Claim(JwtRegisteredClaimNames.Sub, usuario.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, usuario.Email!),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim("sessao", sessaoId.ToString())
            };

            var roles = await _userManager.GetRolesAsync(usuario);
            claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey!));
            var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

            var expiraEm = DateTime.UtcNow.AddDays(7);

            var token = new JwtSecurityToken(
                issuer: jwtIssuer,
                audience: jwtAudience,
                claims: claims,
                expires: expiraEm,
                signingCredentials: credentials
            );

            var tokenString = new JwtSecurityTokenHandler().WriteToken(token);

            return new AuthResponse(tokenString, expiraEm, usuario.Email!, usuario.Id);
        }
    }
}