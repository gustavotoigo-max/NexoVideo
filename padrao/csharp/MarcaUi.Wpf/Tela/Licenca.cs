using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MarcaUi.Licenca;

namespace MarcaUi;

/// <summary>
/// Painel que cobre o menu e as páginas enquanto a licença não está liberada (só na versão Nexotool).
/// Fluxo: retoma o acesso salvo → senão "Entrar pelo navegador" (código conferido no site) → sessão aberta.
/// Some sozinho quando a licença fica ativa; volta se ela for revogada ou a conta for usada em outro computador.
/// </summary>
internal sealed class PainelLicenca : Border
{
    public LicenseGuard Guarda { get; }
    private readonly JanelaPadrao _janela;
    private readonly string _programa;
    private readonly TextBlock _titulo = new TextBlock().Estilo("Marca.TituloDialogo");
    private readonly TextBlock _texto = new TextBlock { Margin = new Thickness(0, 8, 0, 0) }.Estilo("Marca.Texto");
    private readonly Border _caixaCodigo = new() { Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(16, 12, 16, 12), Visibility = Visibility.Collapsed };
    private readonly TextBlock _codigo = new() { FontSize = 26, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _situacao = new TextBlock { Margin = new Thickness(0, 12, 0, 0) }.Estilo("Marca.Secundario");
    private readonly Button _principal = Ext.Botao("Entrar pelo navegador", "primario");
    private readonly Button _secundario = Ext.Botao("Copiar código");
    private readonly Button _link = Ext.Botao("Obter licença no site", "link");
    private DeviceCodeInfo? _pedido;
    private CancellationTokenSource? _espera;
    private Action? _acaoPrincipal, _acaoSecundaria;

    public PainelLicenca(JanelaPadrao janela, string produtoId, string programa)
    {
        _janela = janela; _programa = programa;
        Guarda = Licenciamento.Criar(produtoId, programa);
        SetResourceReference(BackgroundProperty, "Marca.fundo");

        _codigo.SetResourceReference(TextBlock.FontFamilyProperty, "Marca.FonteMono");
        _codigo.SetResourceReference(TextBlock.ForegroundProperty, "Marca.texto");
        _caixaCodigo.Child = _codigo;
        _caixaCodigo.SetResourceReference(BackgroundProperty, "Marca.acao-suave");
        _caixaCodigo.SetResourceReference(CornerRadiusProperty, "Marca.RaioControle");

        var botoes = new DockPanel { Margin = new Thickness(0, 20, 0, 0), LastChildFill = false };
        DockPanel.SetDock(_link, Dock.Left);
        var direita = new Botoes(_secundario, _principal);
        DockPanel.SetDock(direita, Dock.Right);
        _link.Padding = new Thickness(0);
        botoes.Children.Add(_link);
        botoes.Children.Add(direita);

        var conteudo = new StackPanel();
        conteudo.Children.Add(_titulo);
        conteudo.Children.Add(_texto);
        conteudo.Children.Add(_caixaCodigo);
        conteudo.Children.Add(_situacao);
        conteudo.Children.Add(botoes);

        var cartao = new Border
        {
            Width = Padrao.Num("dialogo", "largura") + 80,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = conteudo,
        }.Estilo("Marca.Cartao");
        cartao.Padding = new Thickness(Padrao.Num("dialogo", "padding"));
        Child = cartao;

        _principal.Click += (_, _) => _acaoPrincipal?.Invoke();
        _secundario.Click += (_, _) => _acaoSecundaria?.Invoke();
        _link.Click += (_, _) => Licenciamento.AbrirNoNavegador(Licenciamento.SiteConta);

        Guarda.StatusChanged += st => Dispatcher.BeginInvoke(() => Mostrar(st));
        janela.Closed += (_, _) => { _espera?.Cancel(); try { Task.Run(Guarda.CloseAsync).Wait(TimeSpan.FromSeconds(4)); } catch { } };
        Conectando("Conferindo a licença…");
        Loaded += async (_, _) => Mostrar(await Guarda.ResumeAsync());
    }

    private void Estado(string titulo, string texto, string? principal, Action? acaoPrincipal, string? secundario = null, Action? acaoSecundaria = null)
    {
        _titulo.Text = titulo;
        _texto.Text = texto;
        _principal.Content = principal; _acaoPrincipal = acaoPrincipal;
        _principal.Visibility = principal is null ? Visibility.Collapsed : Visibility.Visible;
        _secundario.Content = secundario; _acaoSecundaria = acaoSecundaria;
        _secundario.Visibility = secundario is null ? Visibility.Collapsed : Visibility.Visible;
        _caixaCodigo.Visibility = Visibility.Collapsed;
        Situacao("");
    }

    /// <summary>Linha de situação; vazia, some (sem deixar o espaço de 12 antes dos botões).</summary>
    private void Situacao(string texto)
    {
        _situacao.Text = texto;
        _situacao.Visibility = texto.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Conectando(string texto)
    {
        Estado($"{_programa} · conta Nexotool", texto, null, null);
        Visibility = Visibility.Visible;
    }

    private void Mostrar(GuardStatus st)
    {
        switch (st.State)
        {
            case GuardState.Authorized:
                Visibility = Visibility.Collapsed;
                _janela.Rodape.Conta.Text = "Licença ativa";
                return;
            case GuardState.Offline when Guarda.IsAuthorized:
                Visibility = Visibility.Collapsed;
                _janela.Rodape.Conta.Text = $"Sem comunicação · liberado por {Math.Ceiling(Guarda.AuthorizedFor.TotalMinutes):0} min";
                return;
            case GuardState.Offline:
                _janela.Rodape.Conta.Text = "Sem comunicação";
                Estado("Sem comunicação com o servidor", st.Message, "Tentar de novo", () => _ = Retomar());
                break;
            case GuardState.Conflict:
                _janela.Rodape.Conta.Text = "Conta em uso em outro computador";
                Estado("Conta em uso", st.Message, "Tentar de novo", () => _ = Retomar(), "Sair da conta", () => _ = Sair());
                break;
            case GuardState.Denied:
                _janela.Rodape.Conta.Text = "Sem licença";
                Estado("Licença não liberada", st.Message + " A licença é liberada pelo site Nexotool, com cupom.",
                    "Tentar de novo", () => _ = Retomar(), "Sair da conta", () => _ = Sair());
                break;
            default:
                if (_pedido != null && _espera != null) return; // aguardando a confirmação no site
                _janela.Rodape.Conta.Text = "Sem conta conectada";
                Estado("Entre com sua conta Nexotool",
                    $"O {_programa} precisa de uma licença ativa na sua conta do site Nexotool. O site abre no navegador e você confirma um código.",
                    "Entrar pelo navegador", () => _ = Entrar());
                if (st.Code is not null) Situacao(st.Message);
                break;
        }
        Visibility = Visibility.Visible;
    }

    private async Task Retomar()
    {
        Conectando("Conectando…");
        Mostrar(await Guarda.ResumeAsync());
    }

    private async Task Sair()
    {
        Conectando("Saindo da conta…");
        await Guarda.LogoutAsync();
    }

    private async Task Entrar()
    {
        Conectando("Pedindo o código ao servidor…");
        try { _pedido = await Guarda.BeginLoginAsync(); }
        catch (NpapException e)
        {
            Estado("Não foi possível começar", e.IsNetwork ? "Sem comunicação com o servidor. Verifique a internet." : e.Message,
                "Tentar de novo", () => _ = Entrar());
            return;
        }
        var pedido = _pedido;
        Estado("Confirme no navegador",
            "O site da Nexotool abriu no navegador. Entre na sua conta, confira se o código abaixo é o mesmo e clique em Autorizar.",
            "Abrir o site de novo", () => Licenciamento.AbrirNoNavegador(pedido.VerificationUriComplete),
            "Copiar código", () => { try { Clipboard.SetText(pedido.UserCode); Situacao("Código copiado."); } catch { } });
        _codigo.Text = pedido.UserCode;
        _caixaCodigo.Visibility = Visibility.Visible;
        Situacao("Aguardando a confirmação no site…");
        Licenciamento.AbrirNoNavegador(pedido.VerificationUriComplete);
        _espera = new CancellationTokenSource();
        GuardStatus st;
        try { st = await Guarda.CompleteLoginAsync(pedido, _espera.Token); }
        catch (OperationCanceledException) { return; }
        finally { _pedido = null; _espera?.Dispose(); _espera = null; }
        Mostrar(st);
    }
}
