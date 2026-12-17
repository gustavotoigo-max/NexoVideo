using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MarcaUi.Licenca;

namespace MarcaUi;

/// <summary>
/// Painel que cobre o menu e as páginas enquanto a licença não está ativa (só na versão Nexotool).
/// Fluxo: licença salva (confere e revalida no site) → senão e-mail e chave do site → ativada.
/// Some sozinho quando a licença fica ativa; volta se o site a cancelar.
/// Mesmo fluxo e textos do painel WinForms e do Python (marca_ui/janela.py).
/// </summary>
internal sealed class PainelLicenca : Border
{
    public LicencaSite Guarda { get; }
    private readonly JanelaPadrao _janela;
    private readonly string _programa;
    private readonly TextBlock _titulo = new TextBlock().Estilo("Marca.TituloDialogo");
    private readonly TextBlock _texto = new TextBlock { Margin = new Thickness(0, 8, 0, 0) }.Estilo("Marca.Texto");
    private readonly TextBox _email = new() { ToolTip = "e-mail da sua conta no site" };
    private readonly TextBox _chave = new() { ToolTip = "WIN-XXXX-XXXX-XXXX-XXXX", CharacterCasing = CharacterCasing.Upper };
    private readonly Formulario _form = new() { Margin = new Thickness(0, 16, 0, 0) };
    private readonly TextBlock _situacao = new TextBlock().Estilo("Marca.Secundario");
    private readonly Button _principal = Ext.Botao("Ativar", "primario");
    private Action? _acao;

    public PainelLicenca(JanelaPadrao janela, string produtoId, string programa)
    {
        _janela = janela; _programa = programa;
        Guarda = Licenciamento.Criar(produtoId, programa);
        SetResourceReference(BackgroundProperty, "Marca.fundo");

        _form.Linha("E-mail", _email);
        _form.Linha("Chave", _chave);

        var link = Ext.Botao("Obter licença no site", "link");
        var conta = Ext.Botao("Ver minha chave", "link");
        link.Padding = new Thickness(0);
        conta.Padding = new Thickness(0);
        conta.Margin = new Thickness(Padrao.Num("controles", "entre-botoes"), 0, 0, 0);
        var botoes = new DockPanel { Margin = new Thickness(0, 20, 0, 0), LastChildFill = false };
        DockPanel.SetDock(link, Dock.Left);
        DockPanel.SetDock(conta, Dock.Left);
        DockPanel.SetDock(_principal, Dock.Right);
        botoes.Children.Add(link);
        botoes.Children.Add(conta);
        botoes.Children.Add(_principal);

        var conteudo = new StackPanel();
        conteudo.Children.Add(_titulo);
        conteudo.Children.Add(_texto);
        conteudo.Children.Add(_form);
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

        _principal.Click += (_, _) => _acao?.Invoke();
        _email.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _chave.Focus(); } };
        _chave.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _acao?.Invoke(); } };
        link.Click += (_, _) => Licenciamento.AbrirNoNavegador(Licenciamento.PaginaDoProduto(produtoId));
        conta.Click += (_, _) => Licenciamento.AbrirNoNavegador(Licenciamento.PaginaDaConta);

        Guarda.Mudou += st => Dispatcher.BeginInvoke(() => Mostrar(st));
        Ocupado("Conferindo a licença…");
        Loaded += async (_, _) => Mostrar(await Guarda.RetomarAsync());
    }

    private void Estado(string titulo, string texto, string? principal = null, Action? acao = null, bool formulario = false)
    {
        _titulo.Text = titulo;
        _texto.Text = texto;
        _principal.Content = principal; _acao = acao;
        _principal.Visibility = principal is null ? Visibility.Collapsed : Visibility.Visible;
        _principal.IsEnabled = true;
        _form.Visibility = formulario ? Visibility.Visible : Visibility.Collapsed;
        Aviso("");
    }

    /// <summary>Linha de situação; vazia, some (sem deixar espaço). O formulário já termina com 12 de espaço.</summary>
    private void Aviso(string texto)
    {
        _situacao.Text = texto;
        _situacao.Visibility = texto.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _situacao.Margin = new Thickness(0, _form.Visibility == Visibility.Visible ? 0 : 12, 0, 0);
    }

    private void Ocupado(string texto)
    {
        Estado($"{_programa} · licença Nexotool", texto);
        Visibility = Visibility.Visible;
    }

    private void Mostrar(SituacaoLicenca st)
    {
        var conta = _janela.Rodape.Conta;
        switch (st.Estado)
        {
            case EstadoLicenca.Autorizado:
                conta.Text = Guarda.Email is { } email ? $"Licença ativa · {email}" : "Licença ativa";
                Visibility = Visibility.Collapsed;
                return;
            case EstadoLicenca.SemComunicacao:
                conta.Text = "Sem comunicação";
                Estado("Sem comunicação com o site", st.Mensagem, "Tentar de novo", () => _ = Retomar());
                break;
            default:
                conta.Text = "Sem licença";
                Estado("Ative a sua licença",
                    $"Informe o e-mail da sua conta no site Nexotool e a chave do {_programa}. " +
                    "A chave aparece em Minha conta, no site, depois que a licença é liberada com o cupom.",
                    "Ativar", () => _ = Ativar(), formulario: true);
                if (st.Codigo is not null) Aviso(st.Mensagem);
                (_email.Text.Length > 0 ? _chave : _email).Focus();
                break;
        }
        Visibility = Visibility.Visible;
    }

    private async Task Retomar()
    {
        Ocupado("Conferindo a licença…");
        Mostrar(await Guarda.RetomarAsync(revalidarEmFundo: false));
    }

    private async Task Ativar()
    {
        _principal.IsEnabled = false;
        Aviso("Ativando…");
        Mostrar(await Guarda.AtivarAsync(_email.Text, _chave.Text));
    }
}
