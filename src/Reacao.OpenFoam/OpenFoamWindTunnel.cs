using Reacao.Core.Model;

namespace Reacao.OpenFoam;

/// <summary>
/// Leva o resultado de uma direção para o que o arquivo guarda (formato 22, ADR 0246): versão, malha, Vk(h), Cp e σ por
/// pano e os campos da janela do escoamento, reduzidos para o arquivo não crescer com a malha.
/// </summary>
public static class OpenFoamWindTunnel
{
    /// <summary>Pontos guardados, no máximo, em cada plano e nas faces da edificação.</summary>
    public const int DefaultMaxPoints = 3000;

    public static WindTunnelDirection ToDirection(
        OpenFoamInstallation installation, OpenFoamCase foamCase, OpenFoamRun run, FlowField? field = null, int maxPoints = DefaultMaxPoints)
    {
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentNullException.ThrowIfNull(foamCase);
        ArgumentNullException.ThrowIfNull(run);
        var d = foamCase.Domain;
        return new WindTunnelDirection(
            foamCase.Direction,
            $"{installation.Line} {installation.Version}",
            foamCase.Inlet.ReferenceSpeed,
            new WindTunnelMesh(d.CellSize, d.Nx, d.Ny, d.Nz, d.SurfaceLevel),
            run.Coefficients.Select(c => new WindTunnelPanel(c.Panel, c.Cp, c.StandardDeviation)).ToList())
        {
            Stable = run.Stable,
            Messages = foamCase.ClosedGaps is { } closed ? [closed, .. run.Messages] : run.Messages,
            Horizontal = field is null ? null : Plane(field.Horizontal, maxPoints),
            Vertical = field is null ? null : Plane(field.Vertical, maxPoints),
            Building = field is null ? null : new WindTunnelSurface(Thin(field.Building.Points, maxPoints), Thin(field.Building.Cp, maxPoints)),
        };
    }

    private static WindTunnelPlane Plane(FlowPlane plane, int maxPoints) =>
        new(Thin(plane.Points, maxPoints), Thin(plane.Velocities, maxPoints));

    // Um a cada k, na ordem das faces do OpenFOAM: onde a malha é mais fina (perto da edificação) sobram mais pontos.
    // shortcut: amostragem por passo fixo, não por área; trocar por grade regular se a janela mostrar buracos.
    internal static IReadOnlyList<T> Thin<T>(IReadOnlyList<T> items, int maxPoints)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPoints, 1);
        if (items.Count <= maxPoints) return items.ToList();
        var step = (int)Math.Ceiling(items.Count / (double)maxPoints);
        return items.Where((_, i) => i % step == 0).ToList();
    }
}
