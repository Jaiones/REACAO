using Reacao.Core.Model;

namespace Reacao.Codes.Nbr;

/// <summary>Prumada de pilar: trechos verticais na mesma posição em planta, de cima para baixo.</summary>
/// <param name="X">Posição em planta.</param>
/// <param name="Y">Posição em planta.</param>
/// <param name="SegmentsTopDown">Trechos, do mais alto ao mais baixo.</param>
/// <param name="FloorElevationsTopDown">Cota do piso no topo de cada trecho, na mesma ordem.</param>
public sealed record ColumnStack(double X, double Y, IReadOnlyList<Member> SegmentsTopDown, IReadOnlyList<double> FloorElevationsTopDown);

/// <summary>Força normal de um trecho de pilar com a redução de cargas variáveis.</summary>
/// <param name="Member">Trecho.</param>
/// <param name="Axial">Força normal da análise para o caso variável.</param>
/// <param name="Reduced">Força normal reduzida: Σ αₙ·ΔNₙ dos pisos acima.</param>
/// <param name="Multiplier">αₙ do piso no topo do trecho.</param>
public sealed record ReducedAxial(Member Member, double Axial, double Reduced, double Multiplier);

/// <summary>
/// Redução de cargas variáveis nos pilares e fundações (NBR 6120:2019, 6.12 e Tabela 19). A parcela de cada piso é a
/// variação da força normal da prumada ao passar por ele (ΔNₙ = Nₙ − Nₙ₋₁, de cima para baixo), e cada parcela recebe
/// o αₙ do piso (<see cref="Nbr6120Rules.ReductionMultipliers"/>). O trecho mais baixo dá a carga da fundação.
/// </summary>
public static class Nbr6120Reduction
{
    /// <summary>
    /// Prumadas de pilar do modelo: barras de pórtico verticais ligadas nó a nó, de cima para baixo. O piso de cada
    /// trecho é o do seu nó superior e a posição é a do pé da prumada.
    /// </summary>
    /// <param name="model">Modelo; pode ser o calculado, com os nós deslocados pela imperfeição geométrica.</param>
    /// <param name="slope">Desvio do prumo aceito, em relação à altura do trecho (h/333 e θ₁ ≤ 1/200 cabem).</param>
    public static IReadOnlyList<ColumnStack> ColumnStacks(StructuralModel model, double slope = 0.01)
    {
        ArgumentNullException.ThrowIfNull(model);
        static Node Top(Member m) => m.Start.Z >= m.End.Z ? m.Start : m.End;
        static Node Foot(Member m) => m.Start.Z >= m.End.Z ? m.End : m.Start;
        var vertical = model.Members.Where(m => m.Behavior == MemberBehavior.Frame && m.Start.Z != m.End.Z
            && Math.Max(Math.Abs(m.Start.X - m.End.X), Math.Abs(m.Start.Y - m.End.Y)) <= slope * Math.Abs(m.Start.Z - m.End.Z));
        var stacks = new List<List<Member>>();
        var byFoot = new Dictionary<int, List<Member>>();
        foreach (var m in vertical.OrderByDescending(m => Top(m).Z))
        {
            if (!byFoot.Remove(Top(m).Id, out var stack))
                stacks.Add(stack = []);
            stack.Add(m);
            byFoot[Foot(m).Id] = stack;
        }

        return stacks.Select(segs => new ColumnStack(Foot(segs[^1]).X, Foot(segs[^1]).Y, segs, segs.Select(m => Top(m).Z).ToList()))
            .OrderBy(s => s.X).ThenBy(s => s.Y).ToList();
    }

    /// <summary>
    /// Força normal reduzida em cada trecho da prumada para um caso de carga variável redutível.
    /// </summary>
    /// <param name="rules">Regras da NBR 6120 (Tabela 19).</param>
    /// <param name="stack">Prumada.</param>
    /// <param name="useAt">Uso do piso em cada cota (<see cref="FloorUse"/>; cobertura e garagem não redutíveis).</param>
    /// <param name="axial">Força normal da análise em cada trecho, para o caso variável (qualquer convenção de sinal).</param>
    public static IReadOnlyList<ReducedAxial> Reduce(Nbr6120Rules rules, ColumnStack stack, Func<double, FloorUse> useAt, Func<Member, double> axial)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(stack);
        ArgumentNullException.ThrowIfNull(useAt);
        ArgumentNullException.ThrowIfNull(axial);
        var alphas = rules.ReductionMultipliers(stack.FloorElevationsTopDown.Select(useAt).ToList());
        var result = new List<ReducedAxial>();
        double above = 0, reduced = 0;
        for (var i = 0; i < stack.SegmentsTopDown.Count; i++)
        {
            var n = axial(stack.SegmentsTopDown[i]);
            reduced += alphas[i] * (n - above);
            above = n;
            result.Add(new ReducedAxial(stack.SegmentsTopDown[i], n, reduced, alphas[i]));
        }

        return result;
    }
}
