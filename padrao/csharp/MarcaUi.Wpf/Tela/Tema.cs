using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Cor = System.Windows.Media.Color;

namespace MarcaUi;

/// <summary>
/// Tema WPF do padrão de janela. Cores, fontes, medidas e raios vêm de <see cref="Padrao"/> (marca da compilação)
/// e viram recursos da aplicação; os estilos (Tela/Estilos.xaml) usam só esses recursos, por DynamicResource,
/// então trocar claro/escuro atualiza tudo na hora.
///
/// Chaves para usar no XAML do programa:
/// <list type="bullet">
/// <item>Pincéis: Marca.cabecalho, Marca.fundo, Marca.superficie, Marca.borda, Marca.borda-campo, Marca.texto, Marca.texto-suave,
/// Marca.acao, Marca.acao-hover, Marca.destaque, Marca.erro, Marca.sucesso, Marca.aviso, Marca.degrade,
/// Marca.acao-suave, Marca.sucesso-suave, Marca.erro-suave, Marca.aviso-suave (fundos de selos), Marca.selecao, Marca.faixa, Marca.texto-cabecalho, Marca.texto-cabecalho-suave, Marca.texto-log.</item>
/// <item>Cores (Color) com o mesmo nome e prefixo Marca.Cor. (ex.: Marca.Cor.acao).</item>
/// <item>Fontes: Marca.FonteInterface, Marca.FonteTitulos, Marca.FonteMono. Tamanhos: Marca.Tam.corpo, Marca.Tam.titulo-pagina…</item>
/// <item>Raios: Marca.RaioControle, Marca.RaioCartao, Marca.RaioDialogo. Sombra: Marca.SombraCartao (null na Nexotool).</item>
/// <item>Estilos: Marca.TituloPagina, Marca.Subtitulo, Marca.RotuloSecao, Marca.Secundario, Marca.Dica, Marca.Mono, Marca.Rotulo,
/// Marca.Botao.Primario, Marca.Botao.Perigo, Marca.Botao.Link, Marca.Log, Marca.Cartao; os demais controles já saem no padrão.</item>
/// </list>
/// </summary>
public static class Tema
{
    public enum Modo { Automatico, Claro, Escuro }

    public static Marca Marca { get; private set; } = Padrao.Carregar(false);
    public static Modo Escolha { get; private set; } = Modo.Automatico;
    public static event Action? Mudou;

    private static string _programa = "MarcaUi";
    private static readonly ResourceDictionary Valores = new();
    private static bool _iniciado;
    private static string Arquivo => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), _programa, "tema.txt");

    internal const string Componente = "pack://application:,,,/MarcaUi.Wpf;component/";

    /// <summary>
    /// Chame uma vez no início (App.OnStartup ou Main), antes de criar janelas. Precisa de um Application.Current.
    /// </summary>
    public static void Iniciar(string programa)
    {
        _programa = programa;
        try
        {
            if (File.Exists(Arquivo))
                Escolha = File.ReadAllText(Arquivo).Trim() switch { "claro" => Modo.Claro, "escuro" => Modo.Escuro, _ => Modo.Automatico };
        }
        catch { }
        Marca = Padrao.Carregar(EscuroAgora());
        var app = Application.Current ?? throw new InvalidOperationException("Crie o Application antes de Tema.Iniciar.");
        if (!_iniciado)
        {
            _iniciado = true;
            Preencher();
            app.Resources.MergedDictionaries.Add(Valores);
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(Componente + "Tela/Estilos.xaml") });
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category == Microsoft.Win32.UserPreferenceCategory.General && Escolha == Modo.Automatico)
                    app.Dispatcher.BeginInvoke(() => Trocar());
            };
        }
    }

    /// <summary>Claro, escuro ou automático (segue o Windows). A escolha fica gravada por programa.</summary>
    public static void Definir(Modo modo)
    {
        Escolha = modo;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Arquivo)!);
            File.WriteAllText(Arquivo, modo switch { Modo.Claro => "claro", Modo.Escuro => "escuro", _ => "automatico" });
        }
        catch { }
        Trocar();
    }

    private static void Trocar()
    {
        var escuro = EscuroAgora();
        if (escuro == Marca.Escuro && _iniciado) return;
        Marca = Padrao.Carregar(escuro);
        Preencher();
        Mudou?.Invoke();
    }

    private static bool EscuroAgora() => Escolha switch
    {
        Modo.Claro => false,
        Modo.Escuro => true,
        _ => SistemaEscuro(),
    };

    public static bool SistemaEscuro()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    // ------------------------------------------------------------------ recursos
    public static Cor C(string nome) => Converter(Marca[nome]);
    public static Cor Converter(System.Drawing.Color c) => Cor.FromRgb(c.R, c.G, c.B);
    public static readonly Cor TextoSobreCabecalho = Cor.FromRgb(0xF8, 0xFA, 0xFC);
    public static readonly Cor TextoSobreCabecalhoSuave = Cor.FromRgb(0xCB, 0xD5, 0xE1);
    public static readonly Cor TextoLog = Cor.FromRgb(0xE6, 0xEC, 0xF5);

    /// <summary>Mistura a com b (t=0 só a, t=1 só b).</summary>
    public static Cor Misturar(Cor a, Cor b, double t) => Cor.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static void Pincel(string nome, Cor cor)
    {
        Valores["Marca.Cor." + nome] = cor;
        var b = new SolidColorBrush(cor);
        b.Freeze();
        Valores["Marca." + nome] = b;
    }

    private static void Preencher()
    {
        foreach (var (nome, cor) in Marca.Cores) Pincel(nome, Converter(cor));
        Pincel("acao-suave", Misturar(C("acao"), C("superficie"), 0.88));
        foreach (var n in new[] { "sucesso", "erro", "aviso" }) Pincel(n + "-suave", Misturar(C(n), C("superficie"), Marca.Escuro ? 0.80 : 0.88));
        Pincel("selecao", Misturar(C("acao"), C("superficie"), 0.82));
        Pincel("faixa", Misturar(C("acao"), C("fundo"), 0.90));
        Pincel("erro-hover", Misturar(C("erro"), Colors.Black, 0.10));
        Pincel("cabecalho-hover", Misturar(C("cabecalho"), Colors.White, 0.10));
        Pincel("cabecalho-apertado", Misturar(C("cabecalho"), Colors.White, 0.18));
        Pincel("cabecalho-traco", Cor.FromArgb(72, 255, 255, 255));
        Pincel("texto-cabecalho", TextoSobreCabecalho);
        Pincel("texto-cabecalho-suave", TextoSobreCabecalhoSuave);
        Pincel("texto-log", TextoLog);
        Pincel("branco", Colors.White);
        var degrade = new LinearGradientBrush(Converter(Marca.DegradeInicio), Converter(Marca.DegradeFim), 0);
        degrade.Freeze();
        Valores["Marca.degrade"] = degrade;

        Valores["Marca.FonteInterface"] = Familia(Marca.FonteInterface);
        Valores["Marca.FonteTitulos"] = Familia(Marca.FonteTitulos);
        Valores["Marca.FonteMono"] = Familia(Marca.FonteMono);
        foreach (var p in Padrao.Comum.GetProperty("texto").EnumerateObject())
            Valores["Marca.Tam." + p.Name] = p.Value[0].GetDouble();
        Valores["Marca.Tam.log"] = Padrao.Num("log", "tamanho");

        Valores["Marca.RaioControle"] = new CornerRadius(Marca.RaioControle);
        Valores["Marca.RaioCartao"] = new CornerRadius(Marca.RaioCartao);
        Valores["Marca.RaioDialogo"] = new CornerRadius(Marca.RaioDialogo);
        Valores["Marca.RaioProgresso"] = new CornerRadius(Padrao.Num("barra-de-progresso", "raio"));
        Valores["Marca.ColunaRotulos"] = new GridLength(Padrao.Num("formulario", "coluna-de-rotulos"));
        Valores["Marca.AlturaControle"] = Padrao.Num("controles", "altura");
        Valores["Marca.BotaoLarguraMinima"] = Padrao.Num("controles", "botao-largura-minima");
        Valores["Marca.AlturaProgresso"] = Padrao.Num("barra-de-progresso", "altura");
        Valores["Marca.LinhaTabela"] = Padrao.Num("tabela", "linha");
        Valores["Marca.CabecalhoTabela"] = Padrao.Num("tabela", "cabecalho");
        Valores["Marca.PaddingCartao"] = new Thickness(Padrao.Num("cartao", "padding"));
        Valores["Marca.PaddingLog"] = new Thickness(Padrao.Num("log", "padding"));
        Valores["Marca.OpacidadeClique"] = Padrao.Num("interacao", "clique-opacidade");
        Valores["Marca.OpacidadeDesabilitado"] = Padrao.Num("interacao", "desabilitado-opacidade");

        // "0 4px 14px rgba(3,35,92,.06)" da Datarestore: sombra suave azul-marinho; Nexotool não tem sombra
        if (Marca.SombraCartao)
        {
            var s = new DropShadowEffect { Color = Cor.FromRgb(3, 35, 92), Opacity = Marca.Escuro ? 0.25 : 0.06 * 2.2, BlurRadius = 14, ShadowDepth = 4, Direction = 270 };
            s.Freeze();
            Valores["Marca.SombraCartao"] = s;
        }
        else Valores["Marca.SombraCartao"] = null;
    }

    // ------------------------------------------------------------------ fontes
    private static readonly Dictionary<string, FontFamily> Familias = new();

    /// <summary>Fontes embutidas da marca (Datarestore: IBM Plex e Montserrat); as do Windows (Segoe, Cascadia) pelo nome.</summary>
    public static FontFamily Familia(string nome)
    {
        if (Familias.TryGetValue(nome, out var f)) return f;
        // Na Datarestore as fontes vão dentro do programa; a do Windows fica de reserva para caracteres que faltarem.
        var reserva = nome.Contains("Mono", StringComparison.Ordinal) ? "Consolas" : "Segoe UI";
        f = Padrao.MarcaDaCompilacao == "datarestore"
            ? new FontFamily(new Uri(Componente), "./Recursos/fontes/#" + nome + ", " + reserva)
            : new FontFamily(nome + ", " + reserva);
        Familias[nome] = f;
        return f;
    }

    // ------------------------------------------------------------------ logotipo e ícone
    private static ImageSource? _logo, _icone;

    public static ImageSource? Logo => _logo ??= Imagem("Recursos/logo-cabecalho.png");
    public static ImageSource? Icone => _icone ??= Imagem("Recursos/icone.ico");

    private static ImageSource? Imagem(string caminho)
    {
        try
        {
            var img = BitmapFrame.Create(new Uri(Componente + caminho), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            img.Freeze();
            return img;
        }
        catch { return null; }
    }
}
