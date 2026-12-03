using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// O OpenSeesPy desta máquina, procurado uma vez só. Os testes da categoria "OpenSees" chamam <see cref="Require"/>:
/// sem o OpenSeesPy, são pulados; com <c>REACAO_OPENSEES_OBRIGATORIO=1</c> (job semanal do CI), falham.
/// </summary>
internal static class OpenSeesAvailability
{
    public const string Category = "OpenSees";
    public const string RequiredVariable = "REACAO_OPENSEES_OBRIGATORIO";

    private static readonly Lazy<LocateResult> Located = new(() => OpenSeesLocator.LocateAsync().GetAwaiter().GetResult());

    public static LocateResult Result => Located.Value;

    public static bool Required => Environment.GetEnvironmentVariable(RequiredVariable) is "1" or "true";

    /// <summary>O Python desta máquina (com ou sem OpenSeesPy), ou pula o teste.</summary>
    public static OpenSeesInstallation RequirePython()
    {
        Assert.SkipWhen(Result.Installation is null && !Required, "Python não encontrado nesta máquina.");
        Assert.NotNull(Result.Installation);
        return Result.Installation!;
    }

    /// <summary>O OpenSeesPy desta máquina, ou pula o teste (ou falha, se for obrigatório).</summary>
    public static OpenSeesInstallation Require()
    {
        Assert.SkipWhen(!Result.IsUsable && !Required, "OpenSeesPy não instalado nesta máquina (python -m pip install openseespy).");
        Assert.True(Result.IsUsable, "OpenSeesPy obrigatório e não encontrado: " + string.Join(" | ", Result.Diagnostics.Select(d => d.Message)));
        return Result.Installation!;
    }
}
