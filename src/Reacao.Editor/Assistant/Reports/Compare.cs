using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// Calcula os dois documentos com o solver e compara, estado a estado (casos, combinações e envoltória do modelo
    /// depois), os maiores valores de <see cref="Peaks"/>. É o antes e depois do <c>reacao_analisar_proposta</c> e do
    /// botão Comparar do painel de propostas. Devolve também o resultado do depois, para as mensagens.
    /// </summary>
    public static (ResultSet After, List<StateComparison> States) Compare(ModelDocument before, ModelDocument after)
    {
        var (_, then, states) = Run(before, after);
        return (then, states);
    }

    /// <summary>
    /// Como <see cref="Compare"/>, e também as barras cujo aproveitamento mais mudou, com o de antes e o de depois e a
    /// verificação que governa (item da norma e combinação), pela mesma norma da aba de verificações. Para "o que muda
    /// se...": a resposta cita a barra, a combinação e o item com os números da tela.
    /// </summary>
    public static (ResultSet After, List<StateComparison> States, CheckChanges? Checks) CompareWithChecks(ModelDocument before, ModelDocument after, int limit = 10)
    {
        var (now, then, states) = Run(before, after);
        if (now.Model is null || then.Model is null)
            return (then, states, null);
        using var profileScope = Catalog.ProfileScope.For(after);
        var nowForces = new ResultDesignForces(now);
        var thenForces = new ResultDesignForces(then);
        if (!thenForces.Combinations.Any(c => c.Ultimate))
            return (then, states, null);
        var beforeModel = ModelOf(before); // o mesmo modelo da leitura anterior: a verificação do antes vem guardada
        var afterModel = ModelBridge.ToModel(after);
        var old = nowForces.Combinations.Any(c => c.Ultimate) ? Design(beforeModel, nowForces, null).Results.ToDictionary(r => r.MemberId) : [];
        var fresh = Design(afterModel, thenForces, [.. afterModel.Members.Select(m => m.Id)]).Results; // com a lista, não toma o lugar da verificação guardada do modelo aberto
        var sections = afterModel.Members.ToDictionary(m => m.Id, m => m.Section.Name);
        double Change(MemberCheckResult r) => old.TryGetValue(r.MemberId, out var o) && o.Checks.Count > 0 ? Math.Abs(r.Utilization - o.Utilization) : double.PositiveInfinity;
        // as que mais mudaram primeiro (nova = sem antes); empate, a que mais trabalha depois
        var rows = fresh.Where(r => r.Checks.Count > 0).OrderByDescending(Change).ThenByDescending(r => r.Utilization).Take(Math.Max(1, limit))
            .Select(r => new CheckChange(r.MemberId, sections[r.MemberId],
                old.TryGetValue(r.MemberId, out var o) && o.Checks.Count > 0 ? o.Utilization : null, r.Utilization,
                old.TryGetValue(r.MemberId, out var o2) ? Situation(o2) : null, Situation(r),
                r.Governing is { } g ? Check(g, trail: false) : null))
            .ToList();
        return (then, states, new CheckChanges(old.Values.Count(r => r.Status == CheckStatus.Fails), fresh.Count(r => r.Status == CheckStatus.Fails), rows));
    }

    /// <summary>Acima disto, a comparação mostra só os casos e a envoltória, sem cada combinação.</summary>
    public const int MaxCombinationsCompared = 40;

    private static (ResultSet Now, ResultSet Then, List<StateComparison> States) Run(ModelDocument before, ModelDocument after)
    {
        // o antes quase sempre já foi calculado pela leitura anterior (mesmo documento): vem do último cálculo guardado
        var now = Analyze(before);
        var then = AnalysisRunner.Run(after, version: 0, Cancel.Value);
        var nowScene = SceneModel.Build(before);
        var thenScene = SceneModel.Build(after);
        // Com muitas combinações, só casos e envoltória: os picos de cada uma custam a amostragem inteira dos diagramas
        // (Beachlife, 1.484 combinações: 85 s por lado), e a lista não caberia na resposta.
        bool Shown(ResultSet r, ResultState s) => s.Kind != ResultKind.Combination || r.States.Count(x => x.Kind == ResultKind.Combination) <= MaxCombinationsCompared;
        var current = now.States.Where(s => Shown(now, s)).ToDictionary(StateName, s => Peaks(s, now, nowScene));
        var states = then.States.Where(s => Shown(then, s)).Select(s =>
        {
            var name = StateName(s);
            return new StateComparison(name, s.Kind.ToString(), current.GetValueOrDefault(name), Peaks(s, then, thenScene));
        }).ToList();
        return (now, then, states);
    }

    /// <summary>Nome do estado para mostrar: a envoltória não tem nome no núcleo, então recebe "Envoltória".</summary>
    public static string StateName(ResultState state) => state.IsEnvelope ? "Envoltória" : state.Name;

    /// <summary>
    /// Maiores valores absolutos de um estado, todos do solver: deslocamento pela mesma regra de reacao_resultados;
    /// esforços pela amostragem dos diagramas da tela (seções da malha e mudanças de carga); reação como a resultante
    /// das forças em cada apoio (na envoltória, com o maior valor absoluto de cada componente).
    /// </summary>
    public static Peaks Peaks(ResultState state, ResultSet result, SceneModel scene)
    {
        if (result.Model is null || (state.State is null && !state.IsEnvelope))
            return new Peaks(0, 0, 0, 0, 0);
        double Max(params DiagramQuantity[] quantities) => quantities
            .SelectMany(q => ResultSampler.Sample(scene, state, q))
            .SelectMany(m => m.Max.Concat(m.Min))
            .Select(Math.Abs).DefaultIfEmpty(0).Max();
        double Reaction(int node)
        {
            if (state.IsEnvelope)
            {
                var (max, min) = state.Envelope!.Reaction(node);
                double A(double a, double b) => Math.Max(Math.Abs(a), Math.Abs(b));
                return Math.Sqrt(Math.Pow(A(max.Fx, min.Fx), 2) + Math.Pow(A(max.Fy, min.Fy), 2) + Math.Pow(A(max.Fz, min.Fz), 2));
            }

            var r = state.State!.Reaction(node);
            return Math.Sqrt(r.Fx * r.Fx + r.Fy * r.Fy + r.Fz * r.Fz);
        }

        var supports = result.Model.Supports.Select(sup => Reaction(sup.Node.Id)).DefaultIfEmpty(0).Max();
        var combinations = result.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null).ToList();
        if (state.IsEnvelope && combinations.Count > 0)
        {
            // O maior valor absoluto da envoltória é o maior dos das combinações; amostrar a envoltória inteira custava 56 s
            // no Beachlife (1.484 combinações), e as combinações em paralelo saem em poucos segundos.
            var each = combinations.AsParallel().Select(c => Peaks(c, result, scene)).ToList();
            return new Peaks(MaxDisplacement(state, result.Model), each.Max(p => p.Normal), each.Max(p => p.Cortante), each.Max(p => p.Momento), supports);
        }

        return new Peaks(MaxDisplacement(state, result.Model), Max(DiagramQuantity.N), Max(DiagramQuantity.Vy, DiagramQuantity.Vz),
            Max(DiagramQuantity.My, DiagramQuantity.Mz), supports);
    }

    /// <summary>Maior deslocamento resultante de nó no estado (m); na envoltória, pelo máximo de cada componente.</summary>
    public static double MaxDisplacement(ResultState state, StructuralModel? model)
    {
        if (model is null)
            return 0;
        var loose = LooseToppingNodes.Of(model);
        var nodes = model.Nodes.Where(n => !loose.Contains(n.Id));
        if (state.IsEnvelope)
            return nodes.Select(n => state.Envelope!.Displacement(n.Id).Max)
                .Select(u => Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz))
                .DefaultIfEmpty(0).Max();
        if (state.State is null)
            return 0;
        return nodes.Select(n => state.State.Displacement(n.Id))
            .Select(u => Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz))
            .DefaultIfEmpty(0).Max();
    }
}

/// <summary>Maiores valores de um estado no modelo antes e depois; o de antes é nulo se o estado não existia.</summary>
public sealed record StateComparison(string Nome, string Tipo, Peaks? Atual, Peaks Proposto);

/// <summary>
/// Maiores valores absolutos de um estado: deslocamento (m), esforço normal e cortante (kN), momento fletor (kN·m) nas
/// barras e reação resultante num apoio (kN). Do solver; a IA só repete.
/// </summary>
public sealed record Peaks(double Deslocamento, double Normal, double Cortante, double Momento, double Reacao);

/// <summary>Barras cujo aproveitamento mais mudou, com o antes e o depois; <c>NaoAtendemAntes</c>/<c>Depois</c> contam o modelo todo.</summary>
public sealed record CheckChanges(int NaoAtendemAntes, int NaoAtendemDepois, IReadOnlyList<CheckChange> Barras);

/// <summary>Uma barra: aproveitamento e situação antes e depois, e a verificação que governa depois.</summary>
public sealed record CheckChange(int No, string Secao, double? Antes, double Depois, string? SituacaoAntes, string SituacaoDepois, CheckInfo? Governa);
