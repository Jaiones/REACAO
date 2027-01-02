using System.Globalization;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.OpenFoam;

/// <summary>
/// Casos de vento com o Cp do OpenFOAM no lugar das tabelas (F.5, ADR 0230, decisões 3 e 4). Mesma forma dos casos do
/// gerador do 5.1c (<see cref="WindCaseGenerator"/>): pressão uniforme q·(Cp − Cpi) em cada pano, na normal, com a
/// origem do formato 15 (direção e Cpi), para o gerador poder substituí-los. O Cp não vai para o arquivo: a descrição
/// do caso diz que veio do OpenFOAM, com a versão, a velocidade e a pasta do caso, que fica como cache fora do arquivo.
/// </summary>
public static class OpenFoamWindCases
{
    /// <summary>Cp abaixo do Ce da tabela por mais que isto (em módulo) gera aviso.</summary>
    public const double TableTolerance = 0.05;

    /// <summary>
    /// O túnel dá carga menor que a tabela: Cp menor em módulo (com folga de <see cref="TableTolerance"/>) ou de sentido
    /// contrário, como sucção onde a tabela dá pressão (a carga da tabela nesse sentido some).
    /// </summary>
    public static bool BelowTable(double cp, double ce) =>
        Math.Abs(cp) < Math.Abs(ce) - TableTolerance || (Math.Abs(ce) > TableTolerance && Math.Sign(cp) != Math.Sign(ce));

    /// <summary>Uma direção rodada: o caso gerado, o resultado lido e onde ficou a pasta do caso.</summary>
    public sealed record Direction(OpenFoamCase Case, OpenFoamRun Run, string CaseDirectory);

    /// <summary>
    /// Monta os casos de cada direção e Cpi. Recusa direção com Cp instável (ADR 0230, decisão 10). Quando as tabelas
    /// da norma cobrem a forma, avisa cada pano em que o OpenFOAM dá carga menor que a tabela (decisão 4).
    /// </summary>
    public static WindGeneration Generate(
        StructuralModel model, Nbr6123 code, OpenFoamInstallation installation, IReadOnlyList<Direction> directions,
        IReadOnlyList<double> cpi, Func<Direction, IReadOnlyDictionary<int, double>?>? tableCe = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(installation);
        if (directions is null || directions.Count == 0) throw new ArgumentException("Nenhuma direção rodada.", nameof(directions));
        if (cpi is null || cpi.Count == 0) throw new ArgumentException("Informe ao menos um Cpi.", nameof(cpi));
        var unstable = directions.Where(d => !d.Run.Stable).ToList();
        if (unstable.Count > 0)
            throw new InvalidOperationException("Cp do OpenFOAM ainda variando; rode mais iterações ou uma malha melhor: " +
                string.Join(" ", unstable.SelectMany(d => d.Run.Messages.Where(m => m.StartsWith("Pano", StringComparison.Ordinal)).Select(m => $"{d.Case.Direction:0}°: {m}"))));

        var warnings = new List<string>
        {
            "OPENFOAM: Cp de CFD (RANS, média), sob responsabilidade do engenheiro; não é ensaio em túnel de vento. " +
            "OPENFOAM® é marca registrada da OpenCFD Limited, que não aprova nem endossa este programa.",
        };
        var cases = new List<WindCase>();
        var q = 0.0;
        foreach (var d in directions)
        {
            var panels = d.Case.Panels.Select(id => model.FindLoadPanel(id) ?? throw new InvalidOperationException($"Pano {id} não está no modelo.")).ToList();
            var center = Center(panels);
            q = code.DynamicPressure(d.Case.Inlet.ReferenceSpeed);
            var cp = d.Run.Coefficients.ToDictionary(k => k.Panel, k => k.Cp);
            var table = (tableCe ?? (x => TableCe(model, code, x.Case.Direction, x.Case.Panels)))(d);
            if (table is not null)
                foreach (var (panel, net) in cp)
                {
                    var value = AsTable(model, d.Case, panel, net);
                    if (table.TryGetValue(panel, out var ce) && BelowTable(value, ce))
                        warnings.Add($"CARGA_MENOR_QUE_A_TABELA: vento {d.Case.Direction:0}°, pano {panel}: Cp = {value:0.00} contra Ce = {ce:0.00} da {code.Designation}:{code.Edition}.");
                }

            foreach (var c in cpi)
            {
                var load = new LoadCase(string.Create(CultureInfo.InvariantCulture, $"Vento {d.Case.Direction:0}° Cpi {c:+0.0#;-0.0#;0} (OpenFOAM)"))
                {
                    Nature = LoadNature.Wind,
                    WindOrigin = new WindCaseOrigin(d.Case.Direction, c),
                };
                load.Description = $"OpenFOAM {installation.Version} ({installation.Line}), gerado pelo Reação: vento a {d.Case.Direction:0}°, " +
                    $"Cpi = {c:0.0#}, Vk(h) = {d.Case.Inlet.ReferenceSpeed:0.##} m/s, q = {q:0.###} kN/m², malha de {d.Case.Domain.CellSize:0.##} m; caso em {d.CaseDirectory}.";
                foreach (var panel in panels)
                {
                    var normal = PlaneGeometry.Normal(panel.Outline);
                    // Pano solto: Cp líquido (frente, do lado da normal do contorno, menos verso), positivo contra a normal; sem Cpi.
                    if (d.Case.FreePanels.Contains(panel.Id))
                    {
                        load.Add(new PanelLoad(panel.Id, -q * cp[panel.Id], LoadDirection.LocalZ));
                        continue;
                    }

                    var outward = Outward(panel, normal, center);
                    // Mesma convenção do 5.1c: q·(Cp − Cpi) positivo empurra para dentro, contra a normal externa.
                    load.Add(new PanelLoad(panel.Id, -q * (cp[panel.Id] - c) * Math.Sign(Vector3.Dot(normal, outward)), LoadDirection.LocalZ));
                }

                cases.Add(new WindCase(load, d.Case.Direction, c));
            }
        }

        return new WindGeneration(cases, q, warnings);
    }

    // Ce da tabela pelo gerador do 5.1c: ele põe q(z)·(Ce − Cpi) médio no pano, então com Cpi = 0 e 1 sai
    // Ce = −L(0)/(L(1) − L(0)), sem depender do q. Nulo quando a forma ou a direção saem das tabelas.
    /// <summary>
    /// Ce da tabela da NBR 6123 de cada pano na direção, pelo gerador do 5.1c com Cpi 0 e 1; nulo sem dados de vento.
    /// Pano sem Cpi na norma (platibanda) fica de fora.
    /// </summary>
    public static IReadOnlyDictionary<int, double>? TableCe(StructuralModel model, Nbr6123 code, double direction, IReadOnlyList<int> panels)
    {
        var w = model.Wind;
        if (w is null) return null;
        try
        {
            var g = WindCaseGenerator.Generate(model, code, w.V0, w.S1, Enum.Parse<TerrainCategory>(w.Category),
                w.BuildingClass is null ? null : Enum.Parse<BuildingClass>(w.BuildingClass), w.S3Group, [0.0, 1.0], [direction], panels);
            var at1 = g.Cases[1].Case.PanelLoads.ToDictionary(l => l.Panel, l => l.Value);
            // Pano sem Cpi na norma (platibanda: força de muro) não tem Ce por essa conta e fica de fora.
            return g.Cases[0].Case.PanelLoads.Where(l => Math.Abs(at1[l.Panel] - l.Value) > 1e-12)
                .ToDictionary(l => l.Panel, l => -l.Value / (at1[l.Panel] - l.Value));
        }
        catch (ArgumentException)
        {
            return null; // forma fora das tabelas: o OpenFOAM é a única fonte
        }
    }

    private static Vector3 Center(IReadOnlyList<LoadPanel> panels)
    {
        var pts = panels.SelectMany(p => p.Outline).ToList();
        return new Vector3((pts.Min(p => p.X) + pts.Max(p => p.X)) / 2, (pts.Min(p => p.Y) + pts.Max(p => p.Y)) / 2, (pts.Min(p => p.Z) + pts.Max(p => p.Z)) / 2);
    }

    /// <summary>
    /// Cp na convenção da tabela (positivo empurra para dentro, contra a normal externa). Pano fechado já vem assim; pano
    /// solto dá o líquido contra a normal do contorno, que pode apontar para dentro: aí o sinal troca. Parede de galpão
    /// aberto com contorno voltado para dentro dava −1,28 a barlavento contra Ce +0,70, e era carga maior, não menor.
    /// </summary>
    public static double AsTable(StructuralModel model, OpenFoamCase foamCase, int panel, double cp)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(foamCase);
        if (!foamCase.FreePanels.Contains(panel) || model.FindLoadPanel(panel) is not { } p) return cp;
        var center = Center(foamCase.Panels.Select(model.FindLoadPanel).OfType<LoadPanel>().ToList());
        var normal = PlaneGeometry.Normal(p.Outline);
        return cp * Math.Sign(Vector3.Dot(normal, Outward(p, normal, center)));
    }

    // Normal externa como no 5.1c: parede (normal quase horizontal) para fora do centro; cobertura para cima.
    private static Vector3 Outward(LoadPanel panel, Vector3 normal, Vector3 center)
    {
        if (Math.Abs(normal.Z) >= 0.05) return normal.Z >= 0 ? normal : normal * -1;
        var c = panel.Outline.Aggregate(Vector3.Zero, (s, v) => s + v) * (1.0 / panel.Outline.Count);
        return Vector3.Dot(normal, c - center) >= 0 ? normal : normal * -1;
    }
}
