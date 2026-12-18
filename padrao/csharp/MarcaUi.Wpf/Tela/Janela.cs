using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using Path = System.Windows.Shapes.Path;

namespace MarcaUi;

/// <summary>
/// Janela principal do padrão (PADRAO-DE-JANELA.md), sem a barra do Windows:
/// cabeçalho 48 (logotipo + nome) → linha degradê 2 → faixa de atualização 40 → [menu 232] + conteúdo → rodapé 32.
/// Mantém arrastar (com Aero Snap), dois cliques para maximizar, redimensionar pelas bordas (6 px),
/// cantos arredondados e sombra do Windows 11.
///
/// <code>
/// var j = new JanelaPadrao("NexoVideo", CanalAtualizacao.DaCompilacao("NexoVideo", "gustavotoigo-max/NexoVideo-download"));
/// var pagina = j.AdicionarSecao("Recuperação");
/// pagina.Titulo("Recuperar vídeos", "Escolha o disco de origem.");
/// pagina.Children.Add(new Cartao("Entrada") { … });
/// j.Show();
/// </code>
/// </summary>
[ContentProperty(nameof(Secoes))]
public class JanelaPadrao : Window
{
    public Cabecalho Cabecalho { get; }
    public FaixaAtualizacao FaixaAtualizacao { get; }
    public MenuLateral Menu { get; }
    public Rodape Rodape { get; }
    private readonly Grid _paginas = new();
    private readonly Grid _area = new();
    private PainelLicenca? _licenca;
    private readonly Border _raiz;
    private Pagina? _conteudo;
    private bool _conteudoNoMenu;
    private int _atual;
    private readonly List<Secao> _pendentes = new();

    /// <summary>Seções declaradas no XAML: &lt;ui:Secao Titulo="Análise" Icone="{StaticResource …}"&gt;…&lt;/ui:Secao&gt;.</summary>
    public ObservableCollection<Secao> Secoes { get; } = new();

    /// <summary>Seção mostrada (índice no menu lateral).</summary>
    public event Action<int>? SecaoMudou;

    public JanelaPadrao(string programa, CanalAtualizacao? canal = null) : this()
    {
        Programa = programa;
        Canal = canal;
    }

    /// <summary>Para usar como raiz de XAML: defina Programa (e Canal no construtor do código).</summary>
    public JanelaPadrao()
    {
        // sem Icon: o WPF usa o ícone do próprio .exe (ApplicationIcon, um por programa e marca)
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var area = SystemParameters.WorkArea;
        var limite = Padrao.Num("janela", "limite-tela");
        MinWidth = Padrao.Item(0, "janela", "minima");
        MinHeight = Padrao.Item(1, "janela", "minima");
        Width = Math.Min(Padrao.Item(0, "janela", "inicial"), Math.Floor(area.Width * limite));
        Height = Math.Min(Padrao.Item(1, "janela", "inicial"), Math.Floor(area.Height * limite));

        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = Padrao.Num("cabecalho", "altura"),
            ResizeBorderThickness = new Thickness(Padrao.Num("janela", "faixa-redimensionar")),
            GlassFrameThickness = new Thickness(0, 0, 0, 1), // 1 px de vidro mantém a sombra do Windows
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });

        SetResourceReference(BackgroundProperty, "Marca.fundo");
        SetResourceReference(ForegroundProperty, "Marca.texto");
        SetResourceReference(FontFamilyProperty, "Marca.FonteInterface");
        SetResourceReference(FontSizeProperty, "Marca.Tam.corpo");

        Cabecalho = new Cabecalho(this);
        FaixaAtualizacao = new FaixaAtualizacao();
        Menu = new MenuLateral { Visibility = Visibility.Collapsed };
        Rodape = new Rodape();
        Menu.Escolhido += MostrarSecao;

        var corpo = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(Cabecalho, Dock.Top);
        var linha = new LinhaDegrade(Padrao.Num("linha-de-destaque", "altura"));
        DockPanel.SetDock(linha, Dock.Top);
        DockPanel.SetDock(FaixaAtualizacao, Dock.Top);
        DockPanel.SetDock(Rodape, Dock.Bottom);
        DockPanel.SetDock(Menu, Dock.Left);
        corpo.Children.Add(Cabecalho);
        corpo.Children.Add(linha);
        corpo.Children.Add(FaixaAtualizacao);
        corpo.Children.Add(Rodape);
        // menu + páginas numa área só, para o painel de licença poder cobrir as duas coisas
        var trabalho = new DockPanel { LastChildFill = true };
        trabalho.Children.Add(Menu);
        trabalho.Children.Add(_paginas);
        _area.Children.Add(trabalho);
        corpo.Children.Add(_area);
        _raiz = new Border { Child = corpo };
        Content = _raiz;

        Secoes.CollectionChanged += (_, e) =>
        {
            if (e.Action != NotifyCollectionChangedAction.Add || e.NewItems is null)
                throw new NotSupportedException("Seções só podem ser acrescentadas.");
            foreach (Secao s in e.NewItems)
                if (_carregando) _pendentes.Add(s); else AdicionarSecao(s); // no XAML, monta quando terminar de carregar
        };
        StateChanged += (_, _) => AjustarMaximizada();
        Tema.Mudou += AplicarModoEscuro;
    }

    private bool _carregando;

    public override void BeginInit() { _carregando = true; base.BeginInit(); }

    public override void EndInit()
    {
        _carregando = false;
        foreach (var s in _pendentes) AdicionarSecao(s);
        _pendentes.Clear();
        base.EndInit();
    }

    /// <summary>Nome do programa: título da janela, cabeçalho e faixa de atualização.</summary>
    public string Programa
    {
        get => Title;
        set { Title = value; Cabecalho.Programa = value; FaixaAtualizacao.Programa = value; }
    }

    /// <summary>Canal de atualização automática (CanalAtualizacao.DaCompilacao). Sem canal, a faixa não consulta nada.</summary>
    public CanalAtualizacao? Canal
    {
        get => FaixaAtualizacao.Canal;
        set => FaixaAtualizacao.Canal = value;
    }

    /// <summary>Página única (ou a primeira seção). Margem 24, cartões empilhados com 16 entre eles.</summary>
    public Pagina Conteudo => _conteudo ??= (Pagina)Hospedar(new Pagina(), true);

    private UIElement Hospedar(UIElement conteudo, bool rolagem)
    {
        UIElement hospede = conteudo;
        if (rolagem)
        {
            if (conteudo is not Pagina)
                conteudo = new Border { Child = conteudo, Margin = new Pagina().Margin };
            hospede = new ScrollViewer
            {
                Content = conteudo,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
            };
        }
        hospede.Visibility = _paginas.Children.Count == _atual ? Visibility.Visible : Visibility.Collapsed;
        _paginas.Children.Add(hospede);
        return conteudo is Border { Child: Pagina p } ? p : conteudo;
    }

    /// <summary>Mais uma seção no menu lateral; o menu aparece a partir da segunda.</summary>
    public Pagina AdicionarSecao(string texto, object? icone = null)
    {
        Pagina pagina;
        if (_conteudo != null && !_conteudoNoMenu) pagina = _conteudo; // a página única vira a primeira seção
        else
        {
            pagina = new Pagina();
            Hospedar(pagina, true);
            _conteudo ??= pagina;
        }
        _conteudoNoMenu = true;
        Menu.Adicionar(texto, icone);
        Menu.Visibility = Menu.Quantidade >= 2 ? Visibility.Visible : Visibility.Collapsed;
        return pagina;
    }

    /// <summary>
    /// Seção com conteúdo próprio. Com rolagem (padrão), o conteúdo ganha a margem 24 e rola na vertical;
    /// sem rolagem, ocupa a área toda e cuida das próprias margens.
    /// </summary>
    public void AdicionarSecao(Secao secao)
    {
        if (_conteudo != null && !_conteudoNoMenu)
            throw new InvalidOperationException("Use Conteudo ou seções, não os dois.");
        _conteudoNoMenu = true;
        Hospedar(secao.Conteudo ?? new Pagina(), secao.Rolagem);
        Menu.Adicionar(secao.Titulo, secao.Icone);
        Menu.Visibility = Menu.Quantidade >= 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Versão Nexotool: só libera a janela com a licença do produto ativada pelo site (e-mail da conta e chave).
    /// Versão Datarestore: não faz nada (abre livre). produtoId = id do produto no site (lib/products.js).
    /// </summary>
    public void ExigirLicenca(string produtoId)
    {
        if (!Licenca.Licenciamento.Exigida || _licenca != null) return;
        _licenca = new PainelLicenca(this, produtoId, Programa);
        _area.Children.Add(_licenca);
    }

    /// <summary>Licença liberada agora (sempre true na Datarestore). Confira antes de operações protegidas.</summary>
    public bool LicencaLiberada => _licenca is null || _licenca.Guarda.Autorizada;

    /// <summary>
    /// Confere de novo a licença, sem rede, antes de uma ação importante (salvar, exportar, recuperar). Sempre true na
    /// Datarestore. Se a licença não vale mais, o painel da licença volta e devolve false:
    /// <c>if (!ConfirmarLicenca()) return;</c>
    /// </summary>
    public bool ConfirmarLicenca() => _licenca is null || _licenca.Guarda.Confirmar();

    /// <summary>Licença do site (null na Datarestore ou antes de <see cref="ExigirLicenca"/>).</summary>
    public Licenca.LicencaSite? GuardaLicenca => _licenca?.Guarda;

    /// <summary>Índice da seção mostrada; mudar aqui também marca o item no menu lateral.</summary>
    public int SecaoAtual
    {
        get => _atual;
        set => Menu.Selecionar(value);
    }

    private void MostrarSecao(int i)
    {
        _atual = i;
        for (int k = 0; k < _paginas.Children.Count; k++)
            _paginas.Children[k].Visibility = k == i ? Visibility.Visible : Visibility.Collapsed;
        SecaoMudou?.Invoke(i);
    }

    // ------------------------------------------------------------------ moldura
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var h = new WindowInteropHelper(this).Handle;
            int redondo = 2; // DWMWCP_ROUND (Windows 11)
            DwmSetWindowAttribute(h, 33, ref redondo, sizeof(int));
        }
        catch { }
        AplicarModoEscuro();
    }

    private void AplicarModoEscuro()
    {
        try
        {
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            int escuro = Tema.Marca.Escuro ? 1 : 0;
            DwmSetWindowAttribute(h, 20, ref escuro, sizeof(int));
        }
        catch { }
    }

    /// <summary>Maximizada sem moldura, o Windows põe parte da janela fora da tela: compensa com margem.</summary>
    private void AjustarMaximizada()
    {
        if (WindowState != WindowState.Maximized) { _raiz.Margin = new Thickness(0); return; }
        try
        {
            var dpi = (uint)Math.Round(VisualTreeHelper.GetDpi(this).PixelsPerInchX);
            double esc = dpi / 96.0;
            int pad = GetSystemMetricsForDpi(92, dpi);
            double fx = (GetSystemMetricsForDpi(32, dpi) + pad) / esc, fy = (GetSystemMetricsForDpi(33, dpi) + pad) / esc;
            _raiz.Margin = new Thickness(fx, fy, fx, fy);
        }
        catch { _raiz.Margin = new Thickness(7); }
    }
}

/// <summary>
/// Página: título, subtítulo e cartões empilhados. Espaços do padrão: título → subtítulo 4, título/subtítulo → primeiro cartão 16,
/// entre cartões 16. Margem 24 em volta.
/// </summary>
public sealed class Pagina : Pilha
{
    public Pagina()
    {
        Margin = new Thickness(Padrao.Item(0, "conteudo", "margem"), Padrao.Item(1, "conteudo", "margem"),
            Padrao.Item(2, "conteudo", "margem"), Padrao.Item(3, "conteudo", "margem"));
    }

    /// <summary>Título 22/600 e subtítulo da página.</summary>
    public Pagina Titulo(string titulo, string subtitulo = "")
    {
        Children.Add(new TextBlock { Text = titulo, Tag = "titulo" }.Estilo("Marca.TituloPagina"));
        if (subtitulo.Length > 0) Children.Add(new TextBlock { Text = subtitulo, Tag = "subtitulo" }.Estilo("Marca.Subtitulo"));
        return this;
    }

    protected override double Espaco(UIElement c, UIElement? proximo)
    {
        if (c is Cartao) return Padrao.Num("conteudo", "entre-cartoes");
        return proximo is TextBlock { Tag: "subtitulo" } ? 4 : Padrao.Num("conteudo", "titulo-ao-primeiro-cartao");
    }
}

/// <summary>
/// Pilha vertical do padrão (página e interior dos cartões): filhos de cima para baixo, largura toda, 12 entre eles.
/// Botões, caixas de marcar e opções mantêm a largura natural.
/// </summary>
public class Pilha : StackPanel
{
    protected virtual double Espaco(UIElement c, UIElement? proximo) => Padrao.Num("formulario", "entre-linhas");

    protected override void OnVisualChildrenChanged(DependencyObject? adicionado, DependencyObject? removido)
    {
        base.OnVisualChildrenChanged(adicionado, removido);
        for (int i = 0; i < Children.Count; i++)
        {
            if (Children[i] is not FrameworkElement f) continue;
            var proximo = i + 1 < Children.Count ? Children[i + 1] : null;
            f.Margin = new Thickness(0, 0, 0, proximo is null ? 0 : Espaco(f, proximo));
            if (f is Button or CheckBox or RadioButton) f.HorizontalAlignment = HorizontalAlignment.Left;
        }
    }
}

/// <summary>
/// Cartão do padrão: superfície, borda de 1 px, raio da marca, padding 20; título opcional em rótulo de seção.
/// No XAML: &lt;ui:Cartao Titulo="Entrada"&gt; controles de cima para baixo &lt;/ui:Cartao&gt;.
/// </summary>
[ContentProperty(nameof(Filhos))]
public sealed class Cartao : Border
{
    public Pilha Itens { get; } = new();
    private TextBlock? _titulo;

    public Cartao() : this("") { }

    public Cartao(string titulo)
    {
        SetResourceReference(StyleProperty, "Marca.Cartao");
        Child = Itens;
        Titulo = titulo;
    }

    /// <summary>Controles do cartão (o título, se houver, fica fora desta lista).</summary>
    public UIElementCollection Filhos => Itens.Children;

    /// <summary>Título em rótulo de seção (maiúsculas). Vazio: sem título.</summary>
    public string Titulo
    {
        get => _titulo?.Text ?? "";
        set
        {
            if (string.IsNullOrEmpty(value)) { if (_titulo != null) Itens.Children.Remove(_titulo); _titulo = null; return; }
            if (_titulo is null)
            {
                _titulo = new TextBlock().Estilo("Marca.RotuloSecao");
                Itens.Children.Insert(0, _titulo);
            }
            _titulo.Text = value.ToUpperInvariant();
        }
    }

    /// <summary>Acrescenta controles de cima para baixo.</summary>
    public Cartao Adicionar(params UIElement[] itens)
    {
        foreach (var i in itens) Itens.Children.Add(i);
        return this;
    }
}

/// <summary>
/// Formulário do padrão: coluna de rótulos de 150 px, 12 px entre linhas, campo ocupa o resto.
/// No código: new Formulario().Linha("Pasta", caixa, botao). No XAML:
/// <code>
/// &lt;ui:Formulario&gt;
///   &lt;ui:LinhaFormulario Rotulo="Pasta de origem"&gt;&lt;TextBox x:Name="Origem" /&gt;&lt;ui:LinhaFormulario.Botao&gt;&lt;Button Content="Escolher…" /&gt;&lt;/ui:LinhaFormulario.Botao&gt;&lt;/ui:LinhaFormulario&gt;
/// &lt;/ui:Formulario&gt;
/// </code>
/// </summary>
[ContentProperty(nameof(Linhas))]
public sealed class Formulario : Grid
{
    /// <summary>Linhas declaradas no XAML (montadas quando o formulário termina de carregar).</summary>
    public ObservableCollection<LinhaFormulario> Linhas { get; } = new();
    private readonly List<LinhaFormulario> _pendentes = new();

    public Formulario()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Padrao.Num("formulario", "coluna-de-rotulos")) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Linhas.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is null) return;
            foreach (LinhaFormulario l in e.NewItems)
                if (_carregando) _pendentes.Add(l); else Montar(l);
        };
    }

    private bool _carregando;

    public override void BeginInit() { _carregando = true; base.BeginInit(); }

    public override void EndInit()
    {
        _carregando = false;
        foreach (var l in _pendentes) Montar(l);
        _pendentes.Clear();
        base.EndInit();
    }

    private void Montar(LinhaFormulario l)
    {
        if (l.Campo is not FrameworkElement campo) throw new InvalidOperationException($"Linha \"{l.Rotulo}\" sem campo.");
        Linha(l.Rotulo, campo, l.Botao);
    }

    public Formulario Linha(string rotulo, FrameworkElement campo, Button? botao = null)
    {
        int r = RowDefinitions.Count;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        double entre = Padrao.Num("formulario", "entre-linhas");
        var l = new TextBlock { Text = rotulo, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, entre) }.Estilo("Marca.Texto");
        SetRow(l, r);
        Children.Add(l);
        FrameworkElement celula = campo;
        if (botao != null)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            campo.Margin = new Thickness(0, 0, Padrao.Num("controles", "entre-botoes"), 0);
            SetColumn(botao, 1);
            g.Children.Add(campo);
            g.Children.Add(botao);
            celula = g;
        }
        if (campo is CheckBox or RadioButton) celula.HorizontalAlignment = HorizontalAlignment.Left;
        celula.Margin = new Thickness(0, 0, 0, entre);
        SetRow(celula, r);
        SetColumn(celula, 1);
        Children.Add(celula);
        return this;
    }
}

/// <summary>Uma linha do <see cref="Formulario"/> no XAML: rótulo, campo (conteúdo) e botão opcional à direita.</summary>
[ContentProperty(nameof(Campo))]
public sealed class LinhaFormulario
{
    public string Rotulo { get; set; } = "";
    public UIElement? Campo { get; set; }
    public Button? Botao { get; set; }
}

/// <summary>Fileira de botões alinhada à direita, 10 entre eles, principal por último.</summary>
public sealed class Botoes : StackPanel
{
    public Botoes() : this(Array.Empty<Button>()) { }

    public Botoes(params Button[] botoes)
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Right;
        double entre = Padrao.Num("controles", "entre-botoes");
        for (int i = 0; i < botoes.Length; i++)
        {
            botoes[i].Margin = new Thickness(i == 0 ? 0 : entre, 0, 0, 0);
            Children.Add(botoes[i]);
        }
    }
}

/// <summary>Atalhos para montar telas em código.</summary>
public static class Ext
{
    public static T Estilo<T>(this T e, string chave) where T : FrameworkElement
    {
        e.SetResourceReference(FrameworkElement.StyleProperty, chave);
        return e;
    }

    /// <summary>Botão do padrão: papel "primario", "perigo", "link" ou vazio (secundário).</summary>
    public static Button Botao(string texto, string papel = "")
    {
        var b = new Button { Content = texto };
        if (papel.Length > 0) b.Estilo(papel switch { "primario" => "Marca.Botao.Primario", "perigo" => "Marca.Botao.Perigo", "link" => "Marca.Botao.Link", _ => throw new ArgumentException(papel) });
        return b;
    }
}

/// <summary>Linha degradê da marca (2 px sob o cabeçalho; 3 px no topo dos diálogos).</summary>
public sealed class LinhaDegrade : Border
{
    public LinhaDegrade(double altura)
    {
        Height = altura;
        SetResourceReference(BackgroundProperty, "Marca.degrade");
    }
}

/// <summary>Cabeçalho escuro de borda a borda: logotipo, traço, nome do programa, ações extras e botões da janela.</summary>
public sealed class Cabecalho : Border
{
    private readonly StackPanel _extras = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _max;
    private readonly TextBlock _nome;

    /// <summary>Nome do programa, à direita do logotipo.</summary>
    public string Programa { get => _nome.Text; set => _nome.Text = value; }

    public Cabecalho(Window janela)
    {
        Height = Padrao.Num("cabecalho", "altura");
        SetResourceReference(BackgroundProperty, "Marca.cabecalho");

        var grade = new DockPanel();
        var direita = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(direita, Dock.Right);
        direita.Children.Add(_extras);
        direita.Children.Add(BotaoJanela("Minimizar", Icones.Minimizar, () => janela.WindowState = WindowState.Minimized, false));
        _max = BotaoJanela("Maximizar", Icones.Maximizar, () => janela.WindowState = janela.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, false);
        direita.Children.Add(_max);
        direita.Children.Add(BotaoJanela("Fechar", Icones.Fechar, janela.Close, true));
        janela.StateChanged += (_, _) =>
        {
            bool m = janela.WindowState == WindowState.Maximized;
            ((Path)_max.Content).Data = m ? Icones.Restaurar : Icones.Maximizar;
            _max.ToolTip = m ? "Restaurar" : "Maximizar";
        };

        var esquerda = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Padrao.Num("cabecalho", "margem-esquerda"), 0, 0, 0) };
        if (Tema.Logo is { } logo)
            esquerda.Children.Add(new Image { Source = logo, Height = Padrao.Num("cabecalho", "logotipo-altura"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        var traco = new Rectangle { Width = 1, Height = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        traco.SetResourceReference(Shape.FillProperty, "Marca.cabecalho-traco");
        esquerda.Children.Add(traco);
        var nome = _nome = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap }.Estilo("Marca.Rotulo");
        nome.SetResourceReference(TextBlock.ForegroundProperty, "Marca.texto-cabecalho");
        esquerda.Children.Add(nome);

        grade.Children.Add(direita);
        grade.Children.Add(esquerda);
        Child = grade;
    }

    /// <summary>Ação extra no cabeçalho, antes dos botões da janela (ex.: Configurações).</summary>
    public void AdicionarAcao(FrameworkElement c)
    {
        WindowChrome.SetIsHitTestVisibleInChrome(c, true);
        c.Margin = new Thickness(4, 0, 4, 0);
        _extras.Children.Add(c);
    }

    private static Button BotaoJanela(string dica, Geometry icone, Action clique, bool fechar)
    {
        var p = new Path
        {
            Data = icone, StrokeThickness = Padrao.Num("cabecalho", "botoes-janela", "traco"),
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Width = Padrao.Num("cabecalho", "botoes-janela", "icone"), Height = Padrao.Num("cabecalho", "botoes-janela", "icone"),
            Stretch = Stretch.None, SnapsToDevicePixels = false,
        };
        p.SetResourceReference(Shape.StrokeProperty, "Marca.branco");
        var b = new Button { Content = p, ToolTip = dica }.Estilo(fechar ? "Marca.BotaoJanela.Fechar" : "Marca.BotaoJanela");
        b.Width = Padrao.Num("cabecalho", "botoes-janela", "largura");
        b.Height = Padrao.Num("cabecalho", "botoes-janela", "altura");
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        b.Click += (_, _) => clique();
        return b;
    }
}

/// <summary>Desenhos dos botões da janela, numa caixa de 10 × 10.</summary>
internal static class Icones
{
    public static readonly Geometry Minimizar = Geometry.Parse("M0,5 L10,5");
    public static readonly Geometry Maximizar = Geometry.Parse("M0,0 L10,0 L10,10 L0,10 Z");
    public static readonly Geometry Restaurar = Geometry.Parse("M0,2 L8,2 L8,10 L0,10 Z M2,0 L10,0 L10,8");
    public static readonly Geometry Fechar = Geometry.Parse("M0,0 L10,10 M10,0 L0,10");
}

/// <summary>Rodapé escuro: status à esquerda, conta/licença e versão à direita.</summary>
public sealed class Rodape : Border
{
    public TextBlock Status { get; }
    public TextBlock Conta { get; }
    public TextBlock Versao { get; }

    public Rodape()
    {
        Height = Padrao.Num("rodape", "altura");
        SetResourceReference(BackgroundProperty, "Marca.cabecalho");
        double m = Padrao.Item(1, "conteudo", "margem");
        Padding = new Thickness(m, 0, m, 0);
        TextBlock T(string texto) => Pintar(new TextBlock { Text = texto, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis }.Estilo("Marca.Secundario"));
        Status = T("Pronto");
        Conta = T("");
        Conta.Margin = new Thickness(0, 0, 16, 0);
        Versao = T("v" + Atualizacao.VersaoAtual.ToString(3));
        var d = new DockPanel();
        DockPanel.SetDock(Versao, Dock.Right);
        DockPanel.SetDock(Conta, Dock.Right);
        d.Children.Add(Versao);
        d.Children.Add(Conta);
        d.Children.Add(Status);
        Child = d;
    }

    private static TextBlock Pintar(TextBlock t)
    {
        t.SetResourceReference(TextBlock.ForegroundProperty, "Marca.texto-cabecalho-suave");
        return t;
    }
}

/// <summary>Menu lateral de seções: 232 px, itens de 40, ícones de 20; item ativo com fundo suave e texto na cor de ação.</summary>
public sealed class MenuLateral : Border
{
    private readonly StackPanel _itens = new() { Margin = new Thickness(0, 16, 0, 0) };
    private readonly string _grupo = "menu" + Guid.NewGuid().ToString("N");
    public event Action<int>? Escolhido;
    public int Quantidade => _itens.Children.Count;

    public MenuLateral()
    {
        Width = Padrao.Num("menu-lateral", "largura");
        BorderThickness = new Thickness(0, 0, 1, 0);
        SetResourceReference(BackgroundProperty, "Marca.superficie");
        SetResourceReference(BorderBrushProperty, "Marca.borda");
        Child = _itens;
    }

    /// <summary>Ícone: Geometry desenhada numa grade de 20 × 20 (traço na cor do texto do item) ou ImageSource.</summary>
    public void Adicionar(string texto, object? icone)
    {
        int indice = _itens.Children.Count;
        object conteudo = texto;
        double tam = Padrao.Num("menu-lateral", "icone");
        FrameworkElement? desenho = icone switch
        {
            Geometry g => new Path { Data = g, Stretch = Stretch.None, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round },
            ImageSource img => new Image { Source = img, Stretch = Stretch.Uniform },
            null => null,
            _ => throw new ArgumentException("Ícone do menu: Geometry ou ImageSource.", nameof(icone)),
        };
        if (desenho != null)
        {
            desenho.Width = tam; desenho.Height = tam;
            desenho.Margin = new Thickness(0, 0, 12, 0);
            if (desenho is Path p)
                p.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) });
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(desenho);
            sp.Children.Add(new TextBlock { Text = texto, VerticalAlignment = VerticalAlignment.Center });
            conteudo = sp;
        }
        var item = new RadioButton { Content = conteudo, GroupName = _grupo, Height = Padrao.Num("menu-lateral", "item-altura"), IsChecked = indice == 0 }.Estilo("Marca.ItemMenu");
        item.Checked += (_, _) => Escolhido?.Invoke(indice);
        _itens.Children.Add(item);
    }

    /// <summary>Marca o item (e mostra a seção dele).</summary>
    public void Selecionar(int indice)
    {
        if (indice >= 0 && indice < _itens.Children.Count) ((RadioButton)_itens.Children[indice]).IsChecked = true;
    }
}

/// <summary>
/// Seção declarada no XAML da janela:
/// <code>
/// &lt;ui:JanelaPadrao x:Class="…" Programa="NexoVideo"&gt;
///   &lt;ui:Secao Titulo="Análise" Icone="{StaticResource Icone.Analise}"&gt; … &lt;/ui:Secao&gt;
/// &lt;/ui:JanelaPadrao&gt;
/// </code>
/// </summary>
[ContentProperty(nameof(Conteudo))]
public sealed class Secao
{
    public string Titulo { get; set; } = "";

    /// <summary>Geometry (desenho de traço, recomendado) ou ImageSource.</summary>
    public object? Icone { get; set; }

    public UIElement? Conteudo { get; set; }

    /// <summary>True: margem 24 e rolagem vertical. False: o conteúdo ocupa a área toda e cuida das margens.</summary>
    public bool Rolagem { get; set; } = true;
}
