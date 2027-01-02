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
            next++;
        }

        foreach (var lc in model.LoadCases)
        {
            cases.Add(new LoadCaseEntry(keys[lc], lc.Name, lc.IncludeSelfWeight, lc.SelfWeightFactor, LoadsOf(lc))
            {
                Nature = lc.Nature,
                Occurrence = lc.Occurrence,
                GammaClass = lc.GammaClass,
                PsiClass = lc.PsiClass,
                Description = lc.Description,
                WindOrigin = lc.WindOrigin,
                Color = lc.Color,
                Imperfection = lc.Imperfection is { } imp
                    ? new ImperfectionEntry(keys[imp.Source], imp.Direction, imp.Angle)
                    : null,
            });
        }

        return SlabsFacingUp(new ModelDocument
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
                .Select(c => new CombinationEntry(c.Name, c.Terms.Select(t => new CombinationTerm(keys[t.Case], t.Factor)).ToImmutableArray())
                {
                    Kind = c.Kind,
                    Description = c.Description,
                })
                .ToImmutableList(),
            LoadGroups = model.LoadGroups
                .Select(g => new LoadGroupEntry(g.Name, g.Relation, g.Cases.Select(c => keys[c]).ToImmutableArray()))
                .ToImmutableList(),
            Criteria = model.Criteria?.Clone(),
            Project = model.Project,
            Wind = model.Wind,
            SeismicCases = model.SeismicCases.ToImmutableList(),
            Connections = model.Connections.ToImmutableList(),
            WindTunnel = model.WindTunnel.ToImmutableList(),
            NeighborBuildings = model.NeighborBuildings.ToImmutableList(),
            Foundations = model.Foundations.ToImmutableList(),
            PileGroups = model.PileGroups.ToImmutableList(),
            StripFootings = model.StripFootings.ToImmutableList(),
            Reinforcements = model.Reinforcements.ToImmutableList(),
            SlabReinforcements = model.SlabReinforcements.ToImmutableList(),
            TimberBuiltUps = model.TimberBuiltUps.ToImmutableList(),
            TimberJoints = model.TimberJoints.ToImmutableList(),
            ProfileDefinitions = model.ProfileDefinitions.ToImmutableList(),
            LoadReductionFloors = model.LoadReductionFloors.ToImmutableList(),
            Stairs = model.Stairs.ToImmutableList(),
            SavedFixLevel = model.SavedFixLevel,
            Analysis = model.Analysis with
            {
                Modal = model.Analysis.Modal with { MassFromLoads = Array.Empty<CaseFactor>(), StiffnessCase = null },
                Buckling = model.Analysis.Buckling with { Case = null },
            },
            AnalysisCases = new AnalysisCaseKeys(
                model.Analysis.Modal.MassFromLoads.Where(t => keys.ContainsKey(t.Case)).Select(t => new CombinationTerm(keys[t.Case], t.Factor)).ToImmutableArray(),
                model.Analysis.Modal.StiffnessCase is { } sc && keys.TryGetValue(sc, out var sk) ? sk : null,
                model.Analysis.Buckling.Case is { } bc && keys.TryGetValue(bc, out var bk) ? bk : null),
            DeflectionGroups = model.DeflectionGroups.ToImmutableList(),
            MemberGroups = model.MemberGroups.ToImmutableList(),
            Pieces = model.Pieces.ToImmutableList(),
            DesignCriteria = model.DesignCriteria.ToImmutableList(),
            BracingPairs = model.BracingPairs.ToImmutableList(),
            AssistantLog = model.AssistantLog.ToImmutableList(),
            Views = model.Views.ToImmutableList(),
            Underlays = model.Underlays.ToImmutableList(),
            Plates = model.Plates.ToImmutableSortedDictionary(p => p.Id, p => p),
            LoadPanels = model.LoadPanels.ToImmutableSortedDictionary(p => p.Id, p => p),
            GridAxes = model.GridAxes.ToImmutableList(),
            Levels = model.Levels.ToImmutableList(),
            Layers = model.Layers.ToImmutableList(),
            LayerAssignments = model.LayerAssignments.ToImmutableDictionary(a => (a.Key.Target, a.Key.Id), a => a.Value),
            NextLoadCaseKey = next,
        });
    }

    /// <summary>
    /// Vira para cima a laje com a normal para baixo (contorno desenhado no sentido horário): "inferior" e "superior" das
    /// armaduras, das nervuras e da punção são lidos pela normal. Contorno, pressão no z local, excentricidade dos cabos e
    /// armadura gravada trocam juntos, e a laje física fica a mesma.
    /// </summary>
    internal static ModelDocument SlabsFacingUp(ModelDocument d)
    {
        var down = d.Plates.Values.Where(p => p.Kind == PlateKind.Slab && PlaneGeometry.Normal(p.Outline).Z < -1e-3).Select(p => p.Id).ToHashSet();
        if (down.Count == 0)
            return d;
        return d with
        {
            Plates = d.Plates.SetItems(down.Select(id => d.Plates[id]).Select(p => KeyValuePair.Create(p.Id, p with
            {
                Outline = p.Outline.Reverse().ToList(),
                Alignment = p.Alignment switch { PlateAlignment.Top => PlateAlignment.Bottom, PlateAlignment.Bottom => PlateAlignment.Top, var x => x },
                Tendons = p.Tendons?.Select(t => t with { Eccentricities = t.Eccentricities.Select(e => -e).ToList() }).ToList(),
            }))),
            LoadCases = d.LoadCases.Select(c => c.Loads.Any(Flips)
                ? c with { Loads = c.Loads.Select(l => Flips(l) && l is PlatePressure p ? p.Times(-1) : l).ToImmutableList() } : c).ToImmutableList(),
            SlabReinforcements = d.SlabReinforcements.Select(r => down.Contains(r.Plate)
                ? r with { BottomX = r.TopX, BottomY = r.TopY, TopX = r.BottomX, TopY = r.BottomY } : r).ToImmutableList(),
        };

        bool Flips(object load) => load is PlatePressure { Direction: ShellLoadDirection.LocalZ } p && down.Contains(p.Plate);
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
            var lc = new LoadCase(entry.Name, entry.IncludeSelfWeight)
            {
                SelfWeightFactor = entry.SelfWeightFactor,
                Nature = entry.Nature,
                Occurrence = entry.Occurrence,
                GammaClass = entry.GammaClass,
                PsiClass = entry.PsiClass,
                Description = entry.Description,
                WindOrigin = entry.WindOrigin,
                Color = entry.Color,
            };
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
                    case PlatePressure l: lc.Add(l); break;
                    case PlateLineLoad l: lc.Add(l); break;
                    case PanelLoad l: lc.Add(l); break;
                    case StairLoad l: lc.Add(l); break;
                    default: throw new InvalidOperationException($"Tipo de carga desconhecido no documento: {load.GetType().Name}");
                }
            }

            model.AddLoadCase(lc);
            byKey[entry.Key] = lc;
        }

        LoadCase Case(int key, string who) => byKey.TryGetValue(key, out var lc)
            ? lc
            : throw new InvalidOperationException($"{who} aponta para um caso de carga que não existe.");

        // Imperfeições depois de todos os casos: o caso de origem pode vir depois na lista.
        foreach (var entry in doc.LoadCases)
        {
            if (entry.Imperfection is { } imp)
            {
                byKey[entry.Key].Imperfection = new ImperfectionLink(
                    Case(imp.SourceKey, $"A imperfeição \"{entry.Name}\""), imp.Direction, imp.Angle);
            }
        }

        foreach (var g in doc.LoadGroups)
            model.AddLoadGroup(g.Name, g.Relation, g.CaseKeys.Select(k => Case(k, $"O grupo \"{g.Name}\"")).ToArray());

        foreach (var c in doc.Combinations)
        {
            var terms = c.Terms.Select(t => (Case(t.CaseKey, $"A combinação \"{c.Name}\""), t.Factor)).ToList();
            model.AddCombination(new LoadCombination(c.Name, terms) { Kind = c.Kind, Description = c.Description });
        }

        model.Criteria = doc.Criteria?.Clone();
        model.Project = doc.Project;
        model.Wind = doc.Wind;
        model.SeismicCases = doc.SeismicCases;
        model.Connections = doc.Connections;
        model.WindTunnel = doc.WindTunnel;
        model.NeighborBuildings = doc.NeighborBuildings;
        model.Foundations = doc.Foundations;
        model.PileGroups = doc.PileGroups;
        model.StripFootings = doc.StripFootings;
        model.Reinforcements = doc.Reinforcements;
        model.SlabReinforcements = doc.SlabReinforcements;
        model.TimberBuiltUps = doc.TimberBuiltUps;
        model.TimberJoints = doc.TimberJoints;
        model.ProfileDefinitions = doc.ProfileDefinitions;
        model.LoadReductionFloors = doc.LoadReductionFloors;
        model.Stairs = doc.Stairs;
        model.SavedFixLevel = doc.SavedFixLevel;
        var cases = doc.AnalysisCases;
        model.Analysis = doc.Analysis with
        {
            Modal = doc.Analysis.Modal with
            {
                MassFromLoads = cases.ModalMass.Select(t => new CaseFactor(Case(t.CaseKey, "A origem das massas do modal"), t.Factor)).ToList(),
                StiffnessCase = cases.ModalStiffnessCaseKey is { } sk ? Case(sk, "O caso de rigidez do modal") : null,
            },
            Buckling = doc.Analysis.Buckling with
            {
                Case = cases.BucklingCaseKey is { } bk ? Case(bk, "A flambagem") : null,
            },
        };

        foreach (var g in doc.DeflectionGroups)
            model.SetDeflectionGroup(g);

        foreach (var g in doc.MemberGroups)
            model.SetMemberGroup(g);

        foreach (var p in doc.Pieces)
            model.SetPiece(p);

        foreach (var c in doc.DesignCriteria)
            model.SetDesignCriterion(c);

        foreach (var pair in doc.BracingPairs.Where(p => Editing.BracingEdits.IsValidPair(doc, p.MemberA, p.MemberB)))
            model.AddBracingPair(pair.MemberA, pair.MemberB);

        foreach (var e in doc.AssistantLog)
            model.AddAssistantEntry(e);

        foreach (var v in doc.Views)
            model.AddView(v);

        foreach (var u in doc.Underlays)
            model.AddUnderlay(u);

        foreach (var p in doc.Plates.Values)
            model.SetPlate(p);

        foreach (var p in doc.LoadPanels.Values)
            model.SetLoadPanel(p);

        foreach (var a in doc.GridAxes)
            model.AddGridAxis(a);

        foreach (var l in doc.Levels)
            model.AddLevel(l);

        foreach (var l in doc.Layers)
            model.AddLayer(l);

        foreach (var ((target, id), layer) in doc.LayerAssignments)
            model.SetLayer(target, id, layer);

        return model;
    }

    /// <summary>Cargas de um caso, na ordem do arquivo: por tipo e, dentro do tipo, na ordem de entrada.</summary>
    internal static ImmutableList<object> LoadsOf(LoadCase lc) =>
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
                .Concat(lc.SolidPressures)
                .Concat(lc.PlatePressures)
                .Concat(lc.PlateLineLoads)
                .Concat(lc.PanelLoads)
                .Concat(lc.StairLoads));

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
