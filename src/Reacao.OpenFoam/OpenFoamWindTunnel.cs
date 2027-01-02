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
            // Frestas fechadas e panos soltos mudam o que o Cp quer dizer: ficam com o resultado, não só nos avisos do caso.
            Messages = [.. foamCase.ClosedGaps is { } closed ? [closed] : Array.Empty<string>(),
                .. foamCase.Warnings.Where(w => w.StartsWith(OpenFoamCase.FreePanelsNote, StringComparison.Ordinal)), .. run.Messages],
            Horizontal = field is null ? null : Plane(field.Horizontal, maxPoints),
            Vertical = field is null ? null : Plane(field.Vertical, maxPoints),
            Building = field is null ? null : new WindTunnelSurface(Thin(field.Building.Points, maxPoints), Thin(field.Building.Cp, maxPoints)),
        };
    }

    /// <summary>Início da mensagem da rodada sem os vizinhos.</summary>
    public const string WithoutNeighborsNote = "Rodada também sem os vizinhos";

    /// <summary>
    /// Junta à direção rodada com os vizinhos a rodada sem eles: cada pano fica com o Cp que dá a maior carga,
    /// |Cp − Cpi| no pior Cpi da lista, porque o abrigo do vizinho pode sumir (demolição) e a NBR 6123 só soma o efeito
    /// dele quando aumenta a carga (6.4.4). Os campos do escoamento ficam os da rodada com os vizinhos.
    /// shortcut: envoltória pano a pano, não um caso alternativo; caso "sem vizinho" à parte pede formato novo no arquivo.
    /// </summary>
    /// <param name="free">Panos soltos: o Cp já é o líquido, sem Cpi, e vale o maior |Cp|.</param>
    public static WindTunnelDirection WithoutNeighbors(WindTunnelDirection with, OpenFoamRun bare, IReadOnlyList<double> cpi, IReadOnlyCollection<int>? free = null)
    {
        ArgumentNullException.ThrowIfNull(with);
        ArgumentNullException.ThrowIfNull(bare);
        IReadOnlyList<double> cs = cpi is { Count: > 0 } ? cpi : [0.0];
        double Load(int panel, double cp) => free?.Contains(panel) == true ? Math.Abs(cp) : cs.Max(c => Math.Abs(cp - c));
        var other = bare.Coefficients.ToDictionary(k => k.Panel);
        var taken = new List<int>();
        var panels = with.Panels.Select(p =>
        {
            if (!other.TryGetValue(p.Panel, out var b) || Load(p.Panel, b.Cp) <= Load(p.Panel, p.Cp)) return p;
            taken.Add(p.Panel);
            return new WindTunnelPanel(p.Panel, b.Cp, b.StandardDeviation);
        }).ToList();
        var note = WithoutNeighborsNote + (taken.Count == 0
            ? ": com os vizinhos a carga já era a maior em todos os panos."
            : $": sem eles a carga foi maior nos panos {string.Join(", ", taken)}, que ficam com o Cp dessa rodada (o abrigo do vizinho pode sumir).");
        return with with
        {
            Panels = panels,
            Stable = with.Stable && bare.Stable,
            Messages = [.. with.Messages ?? [], note, .. bare.Messages.Select(m => "Sem os vizinhos: " + m)],
        };
    }

    /// <summary>
    /// O que mudou no modelo desde a rodada guardada (vazio quando o Cp ainda vale): o caso é refeito pelo modelo atual e
    /// comparado no Vk(h), nos panos e na geometria. A geometria sai dos pontos das faces guardados (<see
    /// cref="WindTunnelDirection.Building"/>): ponto longe de todo pano, mais que uma célula de refino, é pano movido.
    /// shortcut: pano que só cresceu, sem sair do lugar, não aparece; marca exata pede guardar a geometria no arquivo (formato novo).
    /// </summary>
    public static IReadOnlyList<string> Outdated(StructuralModel model, WindTunnelDirection saved)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(saved);
        OpenFoamCase now;
        try
        {
            now = OpenFoamCaseBuilder.Build(model, saved.Direction, OpenFoamLine.OpenCfd, MeshLevel.Coarse);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return [$"O modelo não gera mais o caso: {e.Message}"];
        }

        var reasons = new List<string>();
        if (Math.Abs(now.Inlet.ReferenceSpeed - saved.ReferenceSpeed) > 1e-4 * saved.ReferenceSpeed)
            reasons.Add($"Vk(h) mudou: a rodada usou {saved.ReferenceSpeed:0.##} m/s e o modelo dá {now.Inlet.ReferenceSpeed:0.##} m/s.");
        var ran = saved.Panels.Select(p => p.Panel).ToHashSet();
        if (ran.Except(now.Panels).Order().ToList() is { Count: > 0 } gone)
            reasons.Add($"Panos que saíram do modelo ou do vento: {string.Join(", ", gone)}.");
        if (now.Panels.Except(ran).Order().ToList() is { Count: > 0 } added)
            reasons.Add($"Panos novos, sem Cp: {string.Join(", ", added)}.");
        if (saved.Building is { Points.Count: > 0 } faces)
        {
            var tolerance = 1.5 * saved.Mesh.CellSize / Math.Pow(2, saved.Mesh.SurfaceLevel); // pano solto: face a meia espessura
            var outlines = model.LoadPanels.Where(p => now.Panels.Contains(p.Id)).Select(p => p.Outline).ToList();
            var off = faces.Points.Count(q => outlines.All(o => (OpenFoamCaseBuilder.ClosestOn(o, q) - q).Length > tolerance));
            if (off > 0.01 * faces.Points.Count)
                reasons.Add($"A geometria dos panos mudou desde a rodada ({off} de {faces.Points.Count} pontos das faces fora dos panos).");
        }

        return reasons;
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
