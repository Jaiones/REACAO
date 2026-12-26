using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Reacao.App.Localization;

/// <summary>
/// Textos da interface em PT-BR e EN-US, com troca de idioma sem reiniciar (ADR 0020, decisão 3).
/// Os dicionários ficam em <c>Localization/Strings/&lt;area&gt;.&lt;idioma&gt;.json</c>, embutidos no assembly.
/// A interface liga os textos pelo indexador; ao trocar o idioma, todos os vínculos se atualizam.
/// </summary>
public sealed class Localizer : INotifyPropertyChanged
{
    /// <summary>Idioma padrão.</summary>
    public const string DefaultLanguage = "pt-BR";

    /// <summary>Idiomas disponíveis, na ordem de troca.</summary>
    public static IReadOnlyList<string> Languages { get; } = ["pt-BR", "en-US"];

    // Precisa vir antes de Instance: inicializadores estáticos rodam na ordem do arquivo.
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Tables = LoadAll();

    /// <summary>Instância usada pelas views.</summary>
    public static Localizer Instance { get; } = new();

    private IReadOnlyDictionary<string, string> _current;

    public Localizer(string language = DefaultLanguage)
    {
        Language = Normalize(language);
        _current = Tables[Language];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Disparado depois da troca de idioma.</summary>
    public event EventHandler? LanguageChanged;

    // Preso a cada painel, e não ao Localizer, que vive até o fim do programa: painel fechado sai da memória.
    private readonly ConditionalWeakTable<object, List<Action>> _owned = [];

    /// <summary>Roda depois de cada troca de idioma enquanto <paramref name="owner"/> existir. É o jeito dos painéis que fecham.</summary>
    public void OnLanguageChange(object owner, Action action) => _owned.GetOrCreateValue(owner).Add(action);

    /// <summary>Idioma atual.</summary>
    public string Language { get; private set; }

    /// <summary>Cultura do idioma atual (vírgula decimal no português).</summary>
    public System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.GetCultureInfo(Language);

    /// <summary>Texto da chave no idioma atual. Chave ausente aparece entre colchetes, para ser notada.</summary>
    public string this[string key] => _current.TryGetValue(key, out var text) ? text : $"[{key}]";

    /// <summary>Texto com argumentos (<see cref="string.Format(string, object?[])"/>).</summary>
    public string Format(string key, params object?[] args) =>
        string.Format(System.Globalization.CultureInfo.GetCultureInfo(Language), this[key], args);

    /// <summary>Verifica se a chave existe no idioma atual.</summary>
    public bool Has(string key) => _current.ContainsKey(key);

    /// <summary>Troca o idioma.</summary>
    public void SetLanguage(string language)
    {
        var lang = Normalize(language);
        if (lang == Language)
            return;
        Language = lang;
        _current = Tables[lang];
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
        foreach (var action in _owned.SelectMany(o => o.Value).ToList())
            action();
    }

    /// <summary>Passa para o próximo idioma da lista.</summary>
    public void NextLanguage()
    {
        var i = Languages.ToList().IndexOf(Language);
        SetLanguage(Languages[(i + 1) % Languages.Count]);
    }

    /// <summary>Chaves de um idioma (usado nos testes de paridade).</summary>
    public static IReadOnlyCollection<string> KeysOf(string language) => Tables[language].Keys.ToList();

    /// <summary>Tabela inteira de um idioma (usado nos testes).</summary>
    public static IReadOnlyDictionary<string, string> TableOf(string language) => Tables[language];

    private static string Normalize(string language) =>
        Languages.FirstOrDefault(l => string.Equals(l, language, StringComparison.OrdinalIgnoreCase)) ?? DefaultLanguage;

    // Um arquivo por área e idioma (<area>.<idioma>.json): frentes diferentes mexem em arquivos diferentes.
    private static Dictionary<string, IReadOnlyDictionary<string, string>> LoadAll()
    {
        var asm = Assembly.GetExecutingAssembly();
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        foreach (var lang in Languages)
        {
            var table = new Dictionary<string, string>();
            var names = asm.GetManifestResourceNames().Where(n => n.EndsWith($".{lang}.json", StringComparison.Ordinal)).Order().ToList();
            if (names.Count == 0)
                throw new InvalidDataException($"Sem dicionário para {lang}");
            foreach (var name in names)
            {
                using var stream = asm.GetManifestResourceStream(name)!;
                var part = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
                    ?? throw new InvalidDataException($"Dicionário vazio: {name}");
                foreach (var (key, text) in part)
                    if (!table.TryAdd(key, text))
                        throw new InvalidDataException($"Chave {key} repetida em {name}");
            }
            result[lang] = table;
        }
        return result;
    }
}
