using System.Collections.Immutable;
using Reacao.Core.Model;

namespace Reacao.Editor.Document;

/// <summary>
/// Converte o documento editável ⇄ <see cref="StructuralModel"/> do núcleo (ADR 0020, decisão 5).
/// Abrir e salvar passam pelo <c>ModelFile</c> do núcleo; o App nunca escreve o JSON do modelo.
/// A ida e volta é sem perda: o teste de ida e volta compara o JSON gravado antes e depois.
/// </summary>
public static class ModelBridge
{
    /// <summary>Documento a partir de um modelo do núcleo.</summary>
    public static ModelDocument FromModel(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var keys = new Dictionary<LoadCase, int>(ReferenceEqualityComparer.Instance);
        var cases = ImmutableList.CreateBuilder<LoadCaseEntry>();
        var next = 1;
        foreach (var lc in model.LoadCases)
        {
            keys[lc] = next;
            cases.Add(new LoadCaseEntry(next, lc.Name, lc.IncludeSelfWeight, lc.SelfWeightFactor, LoadsOf(lc)));
            next++;
        }

        return new ModelDocument
        {
            Space = model.Space,
            Nodes = model.Nodes.ToImmutableSortedDictionary(n => n.Id, n => n),
            Members = model.Members.ToImmutableSortedDictionary(m => m.Id, m => m),
            Supports = model.Supports.ToImmutableSortedDictionary(s => s.Node.Id, s => s),
            Shells = model.Shells.ToImmutableSortedDictionary(s => s.Id, s => s),
            Solids = model.Solids.ToImmutableSortedDictionary(s => s.Id, s => s),
            Diaphragms = model.Diaphragms.ToImmutableList(),
            RigidBodies = model.RigidBodies.ToImmutableList(),
            EqualConstraints = model.EqualConstraints.ToImmutableList(),
            LoadCases = cases.ToImmutable(),
            Combinations = model.Combinations
                .Select(c => new CombinationEntry(c.Name, c.Terms.Select(t => new CombinationTerm(keys[t.Case], t.Factor)).ToImmutableArray()))
                .ToImmutableList(),
            NextLoadCaseKey = next,
        };
    }

    /// <summary>
    /// Modelo do núcleo a partir do documento, religando as referências pelo número.
    /// Falha com <see cref="InvalidOperationException"/> se alguma referência apontar para um número que não existe.
    /// </summary>
    public static StructuralModel ToModel(ModelDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var model = new StructuralModel(doc.Space);

        foreach (var n in doc.Nodes.Values)
            model.AddNode(n.Id, n.X, n.Y, n.Z);

        Node N(Node stale) => Find(model.Nodes, stale.Id, model.GetNode, "nó");
        Node[] Ns(IEnumerable<Node> stale) => stale.Select(N).ToArray();

        foreach (var m in doc.Members.Values)
            model.AddMember(m.With(start: N(m.Start), end: N(m.End)));

        foreach (var s in doc.Supports.Values)
            model.AddSupport(s.With(N(s.Node)));

        foreach (var s in doc.Shells.Values)
            model.AddShell(s.With(Ns(s.Nodes)));

        foreach (var s in doc.Solids.Values)
            model.AddSolid(s.With(Ns(s.Nodes)));

        foreach (var d in doc.Diaphragms)
            model.AddDiaphragm(d.Name, Ns(d.Nodes));

        foreach (var d in doc.RigidBodies)
            model.AddRigidBody(d.Name, Ns(d.Nodes));

        foreach (var d in doc.EqualConstraints)
            model.AddEqualConstraint(d.Name, d.Dofs, Ns(d.Nodes));

        Member M(Member stale) => Find(model.Members, stale.Id, model.GetMember, "barra");
        ShellElement S(ShellElement stale) => Find(model.Shells, stale.Id, model.GetShell, "casca");
        SolidElement V(SolidElement stale) => Find(model.Solids, stale.Id, model.GetSolid, "sólido");

        var byKey = new Dictionary<int, LoadCase>();
        foreach (var entry in doc.LoadCases)
        {
            var lc = new LoadCase(entry.Name, entry.IncludeSelfWeight) { SelfWeightFactor = entry.SelfWeightFactor };
            foreach (var load in entry.Loads)
            {
                switch (load)
                {
                    case NodalLoad l: lc.Add(l with { Node = N(l.Node) }); break;
                    case MemberUniformLoad l: lc.Add(l with { Member = M(l.Member) }); break;
                    case MemberDistributedLoad l: lc.Add(l with { Member = M(l.Member) }); break;
                    case MemberPointLoad l: lc.Add(l with { Member = M(l.Member) }); break;
                    case MemberPointMoment l: lc.Add(l with { Member = M(l.Member) }); break;
                    case MemberDistributedMoment l: lc.Add(l with { Member = M(l.Member) }); break;
                    case SupportDisplacement l: lc.Add(l with { Node = N(l.Node) }); break;
                    case MemberTemperatureLoad l: lc.Add(l with { Member = M(l.Member) }); break;
                    case MemberElongation l: lc.Add(l with { Member = M(l.Member) }); break;
                    case ShellPressure l: lc.Add(l with { Shell = S(l.Shell) }); break;
                    case ShellTemperature l: lc.Add(l with { Shell = S(l.Shell) }); break;
                    case ShellPointLoad l: lc.Add(l with { Shell = S(l.Shell) }); break;
                    case ShellEdgeLoad l: lc.Add(l with { Shell = S(l.Shell) }); break;
                    case SolidFaceLoad l: lc.Add(l with { Solid = V(l.Solid) }); break;
                    case SolidTemperature l: lc.Add(l with { Solid = V(l.Solid) }); break;
                    case SolidPressure l: lc.Add(l with { Solid = V(l.Solid) }); break;
                    default: throw new InvalidOperationException($"Tipo de carga desconhecido no documento: {load.GetType().Name}");
                }
            }

            model.AddLoadCase(lc);
            byKey[entry.Key] = lc;
        }

        foreach (var c in doc.Combinations)
        {
            var terms = c.Terms.Select(t => byKey.TryGetValue(t.CaseKey, out var lc)
                ? (lc, t.Factor)
                : throw new InvalidOperationException($"A combinação \"{c.Name}\" aponta para um caso de carga que não existe."));
            model.AddCombination(c.Name, terms.ToArray());
        }

        return model;
    }

    /// <summary>Cargas de um caso, na ordem do arquivo: por tipo e, dentro do tipo, na ordem de entrada.</summary>
    private static ImmutableList<object> LoadsOf(LoadCase lc) =>
        ImmutableList.CreateRange<object>(
            lc.NodalLoads.Cast<object>()
                .Concat(lc.UniformLoads)
                .Concat(lc.DistributedLoads)
                .Concat(lc.PointLoads)
                .Concat(lc.PointMoments)
                .Concat(lc.DistributedMoments)
                .Concat(lc.SupportDisplacements)
                .Concat(lc.TemperatureLoads)
                .Concat(lc.Elongations)
                .Concat(lc.ShellPressures)
                .Concat(lc.ShellTemperatures)
                .Concat(lc.ShellPointLoads)
                .Concat(lc.ShellEdgeLoads)
                .Concat(lc.SolidFaceLoads)
                .Concat(lc.SolidTemperatures)
                .Concat(lc.SolidPressures));

    private static T Find<T>(IReadOnlyCollection<T> _, int id, Func<int, T> get, string what)
    {
        try
        {
            return get(id);
        }
        catch (KeyNotFoundException)
        {
            throw new InvalidOperationException($"O documento aponta para {what} {id}, que não existe.");
        }
    }
}
