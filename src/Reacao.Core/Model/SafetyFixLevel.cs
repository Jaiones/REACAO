using System.Reflection;

namespace Reacao.Core.Model;

/// <summary>
/// Correções contra a segurança (defeitos que deixavam passar uma peça que não passa) com que um projeto foi conferido
/// (ADR 0291). O arquivo guarda as que ele já tem (<see cref="StructuralModel.SavedFixLevel"/>); das que faltam, a tela
/// avisa o que refazer.
/// </summary>
/// <param name="Level">As primeiras <see cref="Numbered"/> correções têm número pela ordem de entrada (ADR 0274): o nível N
/// quer dizer "tem as N primeiras".</param>
/// <param name="Later">As seguintes, sem ordem entre si: os nomes delas, separados por espaço.</param>
public sealed record SafetyFixLevel(int Level, string Later = "")
{
    /// <summary>Correções numeradas. Não muda mais: correção nova é um arquivo em Reacao.Editor/Session/Correcoes.</summary>
    public const int Numbered = 199;

    /// <summary>Todas as correções deste programa; a lista dos arquivos vem da compilação (Reacao.Core.csproj).</summary>
    public static SafetyFixLevel Current { get; } = new(Numbered, Join(typeof(SafetyFixLevel).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Where(a => a.Value == "correcao").Select(a => a.Key["Correcao".Length..])));

    /// <summary>Os nomes das correções sem número.</summary>
    public IReadOnlyList<string> LaterNames => Later.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Junta os nomes em ordem, para dois conjuntos iguais compararem iguais.</summary>
    public static string Join(IEnumerable<string> names) => string.Join(' ', names.Distinct().Order(StringComparer.Ordinal));
}
