using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Resultado do vento dinâmico para a tela: o caso pronto, o modo usado e as forças por cota.</summary>
public sealed record DynamicWindRunResult(DynamicWindCase Wind, int Mode, double Frequency, double MassRatio)
{
    /// <summary>
    /// Caso do 2º modo de flexão na mesma direção (9.4, ξ2 = ξ2*·C2), quando a modal o acha; os efeitos dos dois casos
    /// se combinam pela raiz da soma dos quadrados (9.4.4), não os casos.
    /// </summary>
    public DynamicWindRunResult? Second { get; init; }
}

/// <summary>
/// Vento dinâmico (NBR 6123:2023, 9.4) a partir do documento: massas como as da modal da tela de sismo (casos de massa da
/// configuração ou, sem eles, os permanentes), a modal só com essas massas (a mesma massa do método discreto) e o modo de
/// maior massa mobilizada na direção do vento. A massa dos nós da malha das cascas passa ao nó do documento mais próximo
/// na mesma cota, para o caso cair em nós que existem no documento.
/// </summary>
public static class DynamicWindRun
{
    public static DynamicWindRunResult Run(ModelDocument document, double direction, double v0, double s1, double s3, TerrainCategory category,
        double zeta, double ca, double? width = null, CancellationToken cancellationToken = default)
    {
        var (model, _, _) = AnalysisRunner.Prepare(document);
        if (model is null)
            throw new InvalidOperationException("O modelo não pode ser calculado: veja o painel Mensagens.");
        var settings = model.Analysis.Modal;
        var loads = settings.MassFromLoads.Count > 0
            ? settings.MassFromLoads.Select(t => (t.Case, t.Factor))
            : model.LoadCases.Where(c => c.Nature == LoadNature.Permanent).Select(c => (c, 1.0));
        var raw = MassSource.FromLoads(model, loads, settings.Gravity);
        var kept = model.Nodes.Where(n => document.Nodes.ContainsKey(n.Id)).ToList();
        var masses = new Dictionary<int, double>();
        foreach (var m in raw)
        {
            var target = document.Nodes.ContainsKey(m.Node.Id) ? m.Node
                : kept.Where(n => Math.Abs(n.Z - m.Node.Z) < 1e-3).MinBy(n => Distance(n, m.Node)) ?? kept.MinBy(n => Distance(n, m.Node))!;
            masses[target.Id] = masses.GetValueOrDefault(target.Id) + m.Mass;
        }

        var nodal = masses.Select(kv => new NodalMass(model.GetNode(kv.Key), kv.Value)).ToList();
        var modal = ModalAnalysis.Run(model, 12, cancellationToken, options: new ModalOptions { MaterialMass = false, NodalMasses = nodal });
        var axis = Math.Abs(Math.Round(Math.Cos(direction * Math.PI / 180))) > 0 ? 0 : 1;
        var mode = modal.Modes.MaxBy(m => m.MassRatio[axis]) ?? throw new InvalidOperationException("A análise modal não achou modos.");
        var amplitude = mode.Shape.ToDictionary(kv => kv.Key, kv => axis == 0 ? kv.Value.Ux : kv.Value.Uy);
        var code = new DynamicWind(Nbr6123.Edition2023);
        var wind = code.AlongWindCase(model, direction, masses, amplitude, mode.Frequency, v0, s1, s3, category, zeta, ca, width);

        // 2º modo de flexão: o seguinte em frequência com massa participante na direção do vento (os de torção quase não têm).
        DynamicWindRunResult? second = null;
        if (modal.Modes.Where(m => m.Frequency > mode.Frequency && m.MassRatio[axis] >= 0.01).MinBy(m => m.Frequency) is { } m2)
        {
            var shape2 = m2.Shape.ToDictionary(kv => kv.Key, kv => axis == 0 ? kv.Value.Ux : kv.Value.Uy);
            try
            {
                var wind2 = code.AlongWindCase(model, direction, masses, shape2, m2.Frequency, v0, s1, s3, category, zeta, ca, width, mode: 2);
                second = new DynamicWindRunResult(wind2, m2.Number, m2.Frequency, m2.MassRatio[axis]);
            }
            catch (ArgumentException)
            {
                // fora das curvas do ξ2 da Figura 25: fica só o 1º modo, e a tela avisa
            }
        }

        return new DynamicWindRunResult(wind, mode.Number, mode.Frequency, mode.MassRatio[axis]) { Second = second };
    }

    private static double Distance(Node a, Node b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2));
}
