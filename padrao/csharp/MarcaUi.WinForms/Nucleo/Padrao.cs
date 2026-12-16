using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace MarcaUi;

/// <summary>
/// Leitura do padrão de janela (padrao-janela.json, idêntico nos dois repositórios de identidade) e da marca
/// fixada na compilação (-p:Marca=nexotool|datarestore). O programa nunca escreve cor, fonte ou medida direto:
/// tudo sai daqui.
/// </summary>
public static class Padrao
{
#if MARCA_DATARESTORE
    public const string MarcaDaCompilacao = "datarestore";
#else
    public const string MarcaDaCompilacao = "nexotool";
#endif

    private static readonly Lazy<JsonElement> Raiz = new(() =>
    {
        using var s = typeof(Padrao).Assembly.GetManifestResourceStream("MarcaUi.padrao-janela.json")
                      ?? throw new InvalidOperationException("padrao-janela.json não está embutido.");
        using var doc = JsonDocument.Parse(s);
        return doc.RootElement.Clone();
    });

    /// <summary>Seção "comum": medidas iguais nas duas marcas.</summary>
    public static JsonElement Comum => Raiz.Value.GetProperty("comum");

    public static int Int(params string[] caminho) => (int)Math.Round(Num(caminho));

    public static double Num(params string[] caminho)
    {
        var e = Comum;
        foreach (var p in caminho) e = e.GetProperty(p);
        return e.GetDouble();
    }

    /// <summary>Elemento i de uma lista numérica, ex.: Item(0, "janela", "inicial") = largura inicial.</summary>
    public static double Item(int indice, params string[] caminho)
    {
        var e = Comum;
        foreach (var p in caminho) e = e.GetProperty(p);
        return e[indice].GetDouble();
    }

    public static Marca Carregar(bool escuro, string? marca = null) => Marca.De(Raiz.Value, marca ?? MarcaDaCompilacao, escuro);
}

/// <summary>Valores da marca para um tema (claro ou escuro).</summary>
public sealed record Marca(
    string Id, string Nome, bool Escuro, IReadOnlyDictionary<string, Color> Cores, Color DegradeInicio, Color DegradeFim,
    string FonteInterface, string FonteTitulos, string FonteMono, int RaioControle, int RaioCartao, int RaioDialogo, bool SombraCartao)
{
    public Color this[string nome] => Cores[nome];

    internal static Marca De(JsonElement raiz, string id, bool escuro)
    {
        if (!raiz.GetProperty("marcas").TryGetProperty(id, out var m))
            throw new ArgumentException($"Marca desconhecida: {id}. Use nexotool ou datarestore.", nameof(id));
        var tema = m.GetProperty(escuro ? "escuro" : "claro");
        var cores = new Dictionary<string, Color>(StringComparer.Ordinal);
        Color ini = default, fim = default;
        foreach (var p in tema.EnumerateObject())
        {
            if (p.Name == "degrade") { ini = Hex(p.Value[0].GetString()!); fim = Hex(p.Value[1].GetString()!); }
            else cores[p.Name] = Hex(p.Value.GetString()!);
        }
        return new Marca(id, id == "datarestore" ? "Datarestore" : "Nexotool", escuro, cores, ini, fim,
            m.GetProperty("fonte-interface")[0].GetString()!, m.GetProperty("fonte-titulos")[0].GetString()!,
            m.GetProperty("fonte-mono")[0].GetString()!, m.GetProperty("raio-controle").GetInt32(),
            m.GetProperty("raio-cartao").GetInt32(), m.GetProperty("raio-dialogo").GetInt32(),
            m.GetProperty("sombra-cartao").ValueKind != JsonValueKind.Null);
    }

    public static Color Hex(string hex)
    {
        var v = int.Parse(hex.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromArgb((v >> 16) & 255, (v >> 8) & 255, v & 255);
    }
}
