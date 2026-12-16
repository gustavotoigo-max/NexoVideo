using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MarcaUi;

/// <summary>
/// Faixa de 40 px sob a linha degradê, visível só quando há versão nova. Verifica 3 s depois de abrir e a cada 6 h
/// (só no programa publicado: em Debug não consulta nada). "Atualizar agora" baixa com progresso, confere o SHA-256,
/// fecha o programa e roda o instalador, que reabre a versão nova. Sem internet, nada aparece.
/// </summary>
public sealed class FaixaAtualizacao : Border
{
    /// <summary>Nome do programa na mensagem da faixa.</summary>
    public string Programa { get; set; } = "";

    /// <summary>Canal de atualização; sem canal, nada é consultado.</summary>
    public CanalAtualizacao? Canal { get; set; }
    private readonly TextBlock _mensagem = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
    private readonly ProgressBar _barra = new() { Width = 160, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Button _atualizar = Ext.Botao("Atualizar agora", "primario");
    private readonly Button _novidades = Ext.Botao("O que mudou", "link");
    private readonly Button _depois = Ext.Botao("Depois");
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromHours(6) };
    private VersaoNova? _nova;
    private Version? _dispensada;
    private CancellationTokenSource? _baixando;

    public FaixaAtualizacao(string programa = "", CanalAtualizacao? canal = null)
    {
        Programa = programa; Canal = canal;
        Height = Padrao.Num("faixa-de-atualizacao", "altura");
        Visibility = Visibility.Collapsed;
        double m = Padrao.Item(1, "conteudo", "margem");
        Padding = new Thickness(m, 0, m, 0);
        BorderThickness = new Thickness(0, 0, 0, 1);
        SetResourceReference(BackgroundProperty, "Marca.faixa");
        SetResourceReference(BorderBrushProperty, "Marca.borda");
        _mensagem.Estilo("Marca.Texto");

        double entre = Padrao.Num("controles", "entre-botoes");
        var direita = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in new[] { _novidades, _depois, _atualizar })
        {
            b.Height = 28; b.MinWidth = b == _novidades ? 0 : 96;
            b.Margin = new Thickness(entre / 2, 0, 0, 0);
        }
        direita.Children.Add(_barra);
        direita.Children.Add(_novidades);
        direita.Children.Add(_depois);
        direita.Children.Add(_atualizar);
        var d = new DockPanel();
        DockPanel.SetDock(direita, Dock.Right);
        d.Children.Add(direita);
        d.Children.Add(_mensagem);
        Child = d;

        _atualizar.Click += async (_, _) => await AtualizarAsync();
        _depois.Click += (_, _) => { _dispensada = _nova?.Numero; Visibility = Visibility.Collapsed; };
        _novidades.Click += (_, _) => AbrirNovidades();
        _timer.Tick += async (_, _) => await VerificarAsync();
        Loaded += Iniciar;
        Unloaded += (_, _) => { _timer.Stop(); _baixando?.Cancel(); };
    }

    private void Iniciar(object? s, RoutedEventArgs e)
    {
        Loaded -= Iniciar;
#if !DEBUG
        if (Canal is null) return;
        Atualizacao.LimparVersaoAnterior();
        var primeira = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        primeira.Tick += async (_, _) => { primeira.Stop(); await VerificarAsync(); _timer.Start(); };
        primeira.Start();
#endif
    }

    public async Task VerificarAsync()
    {
        if (Canal is null || _baixando != null) return;
        VersaoNova? v;
        try { v = await Atualizacao.VerificarAsync(Canal, Atualizacao.VersaoAtual); }
        catch { return; } // sem internet, servidor fora etc.: tenta de novo na próxima vez
        if (v is null || v.Numero == _dispensada) return;
        Mostrar(v);
    }

    /// <summary>Mostra a faixa para uma versão (também usado nas capturas de tela do padrão).</summary>
    public void Mostrar(VersaoNova v)
    {
        _nova = v;
        _mensagem.Text = $"Nova versão {v.Numero.ToString(3)} do {Programa} disponível (você usa a {Atualizacao.VersaoAtual.ToString(3)}).";
        _novidades.Visibility = v.NovidadesUrl.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _atualizar.Content = "Atualizar agora";
        _depois.Visibility = Visibility.Visible;
        _barra.Visibility = Visibility.Collapsed;
        Visibility = Visibility.Visible;
    }

    private void AbrirNovidades()
    {
        if (_nova?.NovidadesUrl is { Length: > 0 } url)
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    private async Task AtualizarAsync()
    {
        if (_nova is null || Canal is null) return;
        if (_baixando != null) { _baixando.Cancel(); return; }
        _baixando = new CancellationTokenSource();
        _mensagem.Text = $"Baixando a versão {_nova.Numero.ToString(3)}…";
        _atualizar.Content = "Cancelar";
        _depois.Visibility = Visibility.Collapsed;
        _barra.Value = 0; _barra.Visibility = Visibility.Visible;
        try
        {
            var arquivo = await Atualizacao.BaixarAsync(_nova, Canal.Executavel, new Progress<double>(p => _barra.Value = p), _baixando.Token);
            _mensagem.Text = "Instalando a versão nova. O programa vai fechar e abrir de novo.";
            if (Atualizacao.Aplicar(arquivo)) { Application.Current.Shutdown(); return; }
            Erro("A atualização precisa da permissão de administrador.");
        }
        catch (OperationCanceledException) { Mostrar(_nova); }
        catch (ErroAtualizacao ex) { Erro(ex.Message); }
        catch { Erro("Não foi possível baixar a atualização. Verifique a internet e tente de novo."); }
        finally { _baixando?.Dispose(); _baixando = null; }
    }

    private void Erro(string texto)
    {
        _barra.Visibility = Visibility.Collapsed;
        _depois.Visibility = Visibility.Visible;
        _atualizar.Content = "Tentar de novo";
        _mensagem.Text = texto;
    }
}

/// <summary>
/// Diálogo do padrão: 480 de largura, linha degradê de 3 px no topo, padding 24, botões à direita com o principal por último.
/// <code>if (Dialogo.Confirmar(this, "Apagar 12 arquivos?", "Eles vão para a Lixeira.", "Apagar", perigo: true)) …</code>
/// </summary>
public sealed class Dialogo : Window
{
    private Dialogo(Window? dono, string titulo, string texto, string principal, string? secundario, bool perigo)
    {
        Owner = dono;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        WindowStartupLocation = dono != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        Width = Padrao.Num("dialogo", "largura");
        SizeToContent = SizeToContent.Height;
        UseLayoutRounding = true;
        SetResourceReference(FontFamilyProperty, "Marca.FonteInterface");
        SetResourceReference(FontSizeProperty, "Marca.Tam.corpo");

        double pad = Padrao.Num("dialogo", "padding");
        var bp = Ext.Botao(principal, perigo ? "perigo" : "primario");
        bp.IsDefault = true;
        bp.Click += (_, _) => DialogResult = true;
        var botoes = secundario is null ? new Botoes(bp) : new Botoes(new Button { Content = secundario, IsCancel = true }, bp);
        botoes.Margin = new Thickness(0, 16, 0, 0);

        var corpo = new StackPanel { Margin = new Thickness(pad) };
        corpo.Children.Add(new TextBlock { Text = titulo }.Estilo("Marca.TituloDialogo"));
        corpo.Children.Add(new TextBlock { Text = texto, Margin = new Thickness(0, 8, 0, 0) }.Estilo("Marca.Texto"));
        corpo.Children.Add(botoes);

        var pilha = new DockPanel();
        var linha = new LinhaDegrade(Padrao.Num("dialogo", "linha-topo"));
        DockPanel.SetDock(linha, Dock.Top);
        pilha.Children.Add(linha);
        pilha.Children.Add(corpo);

        var moldura = new Border { Child = pilha, BorderThickness = new Thickness(1), Margin = new Thickness(12), ClipToBounds = true };
        moldura.SetResourceReference(Border.BackgroundProperty, "Marca.superficie");
        moldura.SetResourceReference(Border.BorderBrushProperty, "Marca.borda");
        moldura.SetResourceReference(Border.CornerRadiusProperty, "Marca.RaioDialogo");
        moldura.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.22 };
        // recorte arredondado (a linha degradê do topo acompanha o raio)
        moldura.SizeChanged += (_, _) =>
        {
            var r = Tema.Marca.RaioDialogo;
            pilha.Clip = new System.Windows.Media.RectangleGeometry(new Rect(0, 0, Math.Max(0, moldura.ActualWidth - 2), Math.Max(0, moldura.ActualHeight - 2)), r - 1, r - 1);
        };
        Width += 24; // margem da sombra
        Content = moldura;
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) try { DragMove(); } catch { } };
    }

    public static void Aviso(Window? dono, string titulo, string texto, string ok = "Entendi")
        => new Dialogo(dono, titulo, texto, ok, null, false).ShowDialog();

    public static bool Confirmar(Window? dono, string titulo, string texto, string confirmar, string cancelar = "Cancelar", bool perigo = false)
        => new Dialogo(dono, titulo, texto, confirmar, cancelar, perigo).ShowDialog() == true;
}
