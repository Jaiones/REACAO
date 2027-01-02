using System.Runtime.CompilerServices;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>
/// Flecha das vigas de concreto pela grelha fissurada (opção <see cref="ConcreteCriteriaKeys.CrackedGrid"/>): na combinação
/// quase permanente, cada viga recebe a rigidez de Branson da própria verificação de flecha (NBR 6118:2023, 17.3.2.1.1),
/// (EI)eq/(Ecs·Ic), no lugar do fator de 15.7.3, e a combinação é calculada de novo até a rigidez de todas mudar menos de
/// <see cref="Tolerance"/>, no máximo <see cref="MaximumIterations"/> vezes, sem deixar a rigidez de uma viga subir de uma volta
/// para a outra (a fissura não fecha). Os momentos se redistribuem pela grelha: a viga mais
/// fissurada passa carga às vizinhas. A armadura é a da primeira volta (a adotada, ou a do ELU do cálculo), que não muda entre
/// as voltas, porque as combinações últimas ficam as do cálculo. shortcut: lajes, nervuras geradas e pilares ficam com a rigidez
/// do projeto (os fatores de 15.7.3, se ligados) e a combinação é linear, sem efeito construtivo; iterar também as lajes se a
/// flecha da viga sob laje muito fissurada pedir.
/// </summary>
public static class CrackedGrid
{
    public const int MaximumIterations = 15;
    public const double Tolerance = 0.01;

    private sealed record Pass(ResultSet Origin);

    private static readonly ConditionalWeakTable<ResultSet, Pass> Passes = new();
    private static readonly ConditionalWeakTable<ResultSet, ConditionalWeakTable<StructuralModel, Dictionary<string, Solution?>>> Cache = new();

    /// <summary>Resultado de uma combinação: flechas imediatas por barra do documento e como a iteração terminou.</summary>
    public sealed record Solution(IReadOnlyDictionary<int, double> Deflections, int Iterations, bool Converged, double Change);

    /// <summary>Resultado intermediário de uma volta: a verificação da flecha dele corrige viga a viga, sem pedir a grelha de novo.</summary>
    public static bool IsPass(ResultSet set) => Passes.TryGetValue(set, out _);

    /// <summary>Flecha fissurada da barra na combinação; nula se a combinação não é de serviço calculada ou a conta falhou.</summary>
    public static CrackedDeflection? Deflection(StructuralModel document, ResultSet set, int memberId, string combination)
    {
        if (IsPass(set) || Of(document, set, combination) is not { } s || !s.Deflections.TryGetValue(memberId, out var d))
            return null;
        return new CrackedDeflection(d, s.Iterations, s.Converged, s.Change);
    }

    /// <summary>Calcula (uma vez por resultado, documento e combinação) a grelha fissurada.</summary>
    public static Solution? Of(StructuralModel document, ResultSet set, string combination)
    {
        var byDocument = Cache.GetValue(set, _ => new());
        var byCombination = byDocument.GetValue(document, _ => new());
        lock (byCombination)
        {
            if (!byCombination.TryGetValue(combination, out var s))
                byCombination[combination] = s = Solve(document, set, combination);
            return s;
        }
    }

    private static Solution? Solve(StructuralModel document, ResultSet set, string combination)
    {
        if (set.Model is not { } analysis || set.States.FirstOrDefault(x => x.Kind == ResultKind.Combination && x.Name == combination && x.State is not null) is null)
            return null;
        var beams = document.Members.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material) && Math.Abs(m.End.Z - m.Start.Z) < 0.9 * m.Length).Select(m => m.Id).ToList();
        if (beams.Count == 0)
            return null;
        var pieces = AnalysisRunner.PiecesOf(analysis);
        StructuralModel copy;
        try
        {
            copy = ModelFile.FromJson(ModelFile.ToJson(analysis), out _);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or NotSupportedException)
        {
            return null;
        }

        var qp = copy.Combinations.FirstOrDefault(c => c.Name == combination);
        if (qp is null)
            return null;
        // A primeira volta lê a combinação do cálculo numa cópia marcada como volta: a verificação dela corrige viga a viga, em
        // vez de pedir a grelha de novo (que voltaria aqui).
        ResultSet With(IReadOnlyList<ResultState> states)
        {
            var pass = new ResultSet(set.Version, analysis, states, set.Messages, set.Engine) { Sway = set.Sway, Plumb = set.Plumb, SecondOrder = set.SecondOrder, TwistFactor = set.TwistFactor, Reduced = set.Reduced };
            Passes.AddOrUpdate(pass, new Pass(set));
            return pass;
        }

        var current = With(set.States);
        var original = new ResultDesignForces(set);
        Dictionary<int, double> stiffness = [];
        var (change, iterations) = (double.PositiveInfinity, 0);
        while (iterations < MaximumIterations)
        {
            // Rigidez de Branson de cada viga com os momentos desta volta e a armadura da primeira.
            var service = iterations == 0 ? original : new ResultDesignForces(current);
            var next = new System.Collections.Concurrent.ConcurrentDictionary<int, double>();
            Parallel.ForEach(beams, id =>
            {
                if (ConcreteMemberDesigner.CrackedFactor(document, id, original, combination, service) is > 0 and var r)
                    // A fissura não fecha: a rigidez só desce entre as voltas. Sem isso a viga perto do momento de fissuração
                    // oscilava (perde rigidez, perde momento, volta a ficar íntegra, ganha momento...).
                    next[id] = Math.Min(Math.Min(1, 1 / r), stiffness.GetValueOrDefault(id, 1));
            });
            change = next.Keys.Union(stiffness.Keys).Select(id => Math.Abs(next.GetValueOrDefault(id, 1) - stiffness.GetValueOrDefault(id, 1))).DefaultIfEmpty(0).Max();
            if (iterations > 0 && change < Tolerance)
                break;
            stiffness = new(next);
            iterations++;
            foreach (var (id, factor) in stiffness)
                foreach (var piece in pieces?.GetValueOrDefault(id)?.Select(p => p.Member) ?? [id])
                    if (copy.Members.FirstOrDefault(x => x.Id == piece) is { } member)
                        copy.ReplaceMember(member.WithModifiers((member.Modifiers ?? new StiffnessModifiers()) with { BendingY = factor }));
            CombinedResult state;
            try
            {
                state = CombinationAnalysis.Run(copy, qp);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException)
            {
                return null;
            }

            // A combinação recalculada no lugar da do cálculo, com o mesmo modelo (mesmos números de nós e barras): as combinações
            // últimas, e com elas a armadura, ficam as do cálculo.
            current = With([.. set.States.Select(x => x.Kind == ResultKind.Combination && x.Name == combination ? x with { State = state } : x)]);
        }

        var forces = new ResultDesignForces(current);
        var deflections = beams.Select(id => (id, d: forces.Deflection(id, combination))).Where(p => p.d is not null).ToDictionary(p => p.id, p => p.d!.Value);
        return new Solution(deflections, iterations, change < Tolerance, change);
    }
}
