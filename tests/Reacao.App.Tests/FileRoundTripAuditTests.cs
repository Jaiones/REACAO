using System.Collections;
using Reacao.Connections.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Auditoria do arquivo: um modelo com todas as listas do <see cref="StructuralModel"/> preenchidas passa por salvar,
/// abrir e salvar de novo sem perder nada, e apagar qualquer elemento citado por outro registro deixa um arquivo que abre.
/// O caso que motivou foi um modelo que gravava e não abria de volta (vento com V0 = 0, PR #833).
/// </summary>
public sealed class FileRoundTripAuditTests
{
    [Fact]
    public void Every_list_of_the_model_survives_save_open_save()
    {
        var model = Full();
        var empty = typeof(StructuralModel).GetProperties()
            .Where(p => p.GetValue(model) is null or IEnumerable and not string && (p.GetValue(model) is not IEnumerable e || !e.Cast<object>().Any()))
            .Select(p => p.Name).ToList();
        Assert.Empty(empty); // lista nova no modelo: preencher aqui para entrar na auditoria

        var json = ModelFile.ToJson(model);
        var back = ModelFile.FromJson(json);
        Assert.Equal(json, ModelFile.ToJson(back));
        Assert.Equal(json, ModelFile.ToJson(ModelBridge.ToModel(ModelBridge.FromModel(back))));
    }

    [Fact]
    public void Deleting_anything_referenced_leaves_a_file_that_opens_and_is_stable()
    {
        var model = Full();
        var doc = ModelBridge.FromModel(model);
        var members = model.Connections.SelectMany(c => new[] { c.SupportingMember, c.SupportedMember })
            .Concat(model.MemberGroups.SelectMany(g => g.Members)).Concat(model.Pieces.SelectMany(p => p.Members))
            .Concat(model.DeflectionGroups.SelectMany(g => g.Members)).Concat(model.BracingPairs.SelectMany(b => new[] { b.MemberA, b.MemberB }))
            .Concat(model.Reinforcements.Select(r => r.Member)).Concat(model.TimberBuiltUps.Select(t => t.Member))
            .Concat(model.TimberJoints.SelectMany(j => j.Members)).Where(id => id > 0).Distinct();
        var nodes = model.Connections.Select(c => c.Node).Concat(model.Foundations.SelectMany(f => f.Nodes))
            .Concat(model.TimberJoints.Select(j => j.Node)).Concat(model.PileGroups.SelectMany(g => g.Nodes)).Concat(model.LayerAssignments.Keys.Where(k => k.Target == LayerTarget.Node).Select(k => k.Id))
            .Concat(model.Shells.SelectMany(s => s.Nodes.Select(n => n.Id))).Concat(model.Diaphragms.SelectMany(d => d.Nodes.Select(n => n.Id))).Distinct();

        var edits = members.Select(id => ModelEdits.DeleteMembers([id]))
            .Concat(nodes.Select(id => ModelEdits.DeleteNodes([id])))
            .Concat(model.Plates.Select(p => PlateEdits.DeletePlates([p.Id])))
            .Concat(model.LoadPanels.Select(p => PanelEdits.Delete(p.Id)));
        foreach (var edit in edits)
        {
            var json = ModelFile.ToJson(ModelBridge.ToModel(edit.Apply(doc)));
            Assert.Equal(json, ModelFile.ToJson(ModelFile.FromJson(json)));
        }
    }

    /// <summary>
    /// O IFC do Reação volta com fundações, escadas, ligações, grupos, armaduras, madeira, sismo e panos (com as cargas
    /// de pano no lugar das partes repartidas nas barras), pelo conjunto Reacao_Model.
    /// </summary>
    [Fact]
    public void Ifc_brings_back_what_points_to_nodes_and_members()
    {
        var model = Full();
        var import = Reacao.Interop.Ifc.IfcImporter.Import(Reacao.Interop.Ifc.IfcExporter.Export(model).Text);
        var back = import.Model;
        int[] Counts(StructuralModel m) =>
        [
            m.Foundations.Count, m.StripFootings.Count, m.Stairs.Count, m.PileGroups.Count, m.Connections.Count, m.Reinforcements.Count, m.SlabReinforcements.Count,
            m.TimberBuiltUps.Count, m.TimberJoints.Count, m.MemberGroups.Count, m.Pieces.Count, m.DeflectionGroups.Count, m.BracingPairs.Count,
            m.LoadGroups.Count, m.SeismicCases.Count, m.LoadPanels.Count, m.LoadCases.Sum(c => c.PanelLoads.Count), m.LoadCases.Sum(c => c.StairLoads.Count),
        ];
        Assert.True(Counts(model).SequenceEqual(Counts(back)), $"{string.Join(",", Counts(model))} -> {string.Join(",", Counts(back))}; {string.Join(" | ", import.Warnings)}");
        Assert.Equal(model.LoadCases.Sum(c => c.DistributedLoads.Count), back.LoadCases.Sum(c => c.DistributedLoads.Count));
        // As faixas do vento (formato 65) voltam junto com a carga do pano.
        Assert.Equal(model.LoadCases.SelectMany(c => c.PanelLoads), back.LoadCases.SelectMany(c => c.PanelLoads));
    }

    [Fact]
    public void Every_exchange_format_counts_what_it_leaves_out()
    {
        var model = Full();
        var dxf = ExchangeLosses.Warning(model, ExchangeParts.None)!;
        var csv = ExchangeLosses.Warning(model, ExchangeParts.Supports | ExchangeParts.Loads | ExchangeParts.Combinations | ExchangeParts.Plates | ExchangeParts.LoadPanels | ExchangeParts.Shells)!;
        var ifc = Assert.Single(Reacao.Interop.Ifc.IfcExporter.Export(model).Warnings, w => w.StartsWith("Não exportados", StringComparison.Ordinal));

        foreach (var text in new[] { dxf, csv })
        {
            Assert.Contains($"{model.Connections.Count} ligação(ões)", text);
            Assert.Contains("1 fundação(ões)", text);
            Assert.Contains("2 peça(s) composta(s) e ligação(ões) de madeira", text);
            Assert.Contains("1 sólido(s)", text);
        }

        Assert.Contains("1 faixa(s) do vento em carga de pano", csv);
        Assert.DoesNotContain("faixa(s) do vento", ifc);

        // O IFC leva ligações, fundações e o resto que aponta para nós e barras no conjunto Reacao_Model, só para o Reação.
        Assert.Contains("1 sólido(s)", ifc);
        Assert.DoesNotContain("ligação(ões)", ifc);
        var own = Assert.Single(Reacao.Interop.Ifc.IfcExporter.Export(model).Warnings, w => w.StartsWith("Só o Reação lê de volta", StringComparison.Ordinal));
        Assert.Contains($"{model.Connections.Count} ligação(ões)", own);
        Assert.Contains("1 fundação(ões)", own);
        Assert.Contains("2 peça(s) composta(s) e ligação(ões) de madeira", own);

        Assert.Contains("apoio(s)", dxf);
        Assert.DoesNotContain("apoio(s)", csv);
        Assert.DoesNotContain("casca(s)", csv);
        Assert.Contains("1 casca(s)", ifc);
        Assert.DoesNotContain("placa(s)", ifc);
        Assert.Null(ExchangeLosses.Warning(new StructuralModel(), ExchangeParts.None));
    }

    /// <summary>O exemplo do galpão com mezanino, com ligações geradas e um registro de cada lista que ele não tem.</summary>
    internal static StructuralModel Full()
    {
        var m = ModelFile.FromJson(Examples.Read("galpao-mezanino.reacao"));
        m.Connections = [.. m.Connections, .. ConnectionGenerator.GeneratePreferred(m, new ConnectionPreference()).Connections.Select(c => ConnectionStamp.Stamp(m, c))];
        var column = m.Members.First(x => Math.Abs(x.Start.Z - x.End.Z) > 1 && x.Start.Z < 0.01);
        var top = column.End.Id;
        m.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(column.Start.Id, 0.2, 0.3)], 1.5, 1.5, 0.5, 0.05, 25000) { SoilPressure = 200, SoilFriction = 0.4, EdgeHeight = 0.25, TopMargin = 0.025 }];
        m.StripFootings = [new StripFooting(1, 0.14, 12, 0.5, 0.25, 0.05, 25000, 150) { Dead = 30, Live = 5, FillHeight = 0.4, FillUnitWeight = 17, SoilFriction = 0.4, Main = new(0.008, 0.15), Distribution = new(0.0063, 0.2) }];
        m.PileGroups = [new PileGroup(1, m.Supports.Take(3).Select(s => s.Node.Id).ToList(), 0.4, 15, 0.8) { Capacity = 400 }];
        m.Reinforcements = [new MemberReinforcement(column.Id) { Longitudinal = new BarSet(4, 0.016) }];
        m.TimberBuiltUps = [new MemberTimberBuiltUp(column.Id, TimberBuiltUpKind.SpacedColumn, [new(0.06, 0.16)], new(TimberFastenerType.Bolt, 0.012, 400e3)) { Pieces = 2 }];
        m.TimberJoints = [new TimberJoint(1, top, m.Members.Where(x => x.Start.Id == top || x.End.Id == top).Select(x => x.Id).Take(2).ToList(), TimberJointKind.Notch) { Depth = 0.03, Heel = 0.2 }];

        var beams = m.Members.Where(x => Math.Abs(x.Start.Z - x.End.Z) < 1e-6).ToList();
        var (a, b) = beams.SelectMany(p => beams.Where(q => q.Start.Id == p.End.Id
            && Math.Abs((p.End.X - p.Start.X) * (q.End.Y - q.Start.Y) - (p.End.Y - p.Start.Y) * (q.End.X - q.Start.X)) < 1e-9).Select(q => (p, q))).First();
        m.SetMemberGroup(new MemberGroup("G1", [a.Id, column.Id]));
        m.SetPiece(new MemberPiece("P1", [a.Id, b.Id]));
        m.SetDeflectionGroup(new DeflectionGroup("D1", [a.Id, b.Id], new DeflectionLimits()));
        m.ReplaceMember(b.WithWebOpenings([new MemberWebOpening(b.Length / 2, 0, 0.1, 0.1, WebOpeningShape.Circle),
            new MemberWebOpening(b.Length / 4, 0, 0.12, 0.06, WebOpeningShape.Rectangle, 0.01, new WebOpeningReinforcement(0.04, 0.006, 0.05, true))]));

        var plate = m.Plates.First();
        var panel = m.LoadPanels.First();
        m.AddLayer(new Layer("Camada"));
        m.SetLayer(LayerTarget.Member, column.Id, "Camada");
        m.SetLayer(LayerTarget.Node, top, "Camada");
        m.SetLayer(LayerTarget.Plate, plate.Id, "Camada");
        m.SetLayer(LayerTarget.LoadPanel, panel.Id, "Camada");
        m.SlabReinforcements = [new SlabReinforcement(plate.Id) { BottomX = new SlabBars(0.008, 0.15) }];
        m.Wind = (m.Wind ?? new WindSettings()) with { DominantOpening = new WindDominantOpening(panel.Id, 2), IsolatedFriction = 0.3, GlobalDrag = new WindGlobalDrag(1.3, null, true) };
        m.NeighborBuildings = [new NeighborBuilding([new(40, 0, 0), new(50, 0, 0), new(50, 10, 0), new(40, 10, 0)], 10)];
        m.WindTunnel = [new WindTunnelDirection(0, "v2406", 32.5, new WindTunnelMesh(0.8, 120, 60, 30, 3), [new(panel.Id, -0.6, 0.02)])];
        m.ProfileDefinitions = [new ProfileDefinition("CX 100", "rhs", new Dictionary<string, double> { ["h"] = 0.1, ["b"] = 0.1, ["t"] = 0.004 })];
        m.LoadReductionFloors = [new LoadReductionFloor(3, "escritorio", true)];
        m.SavedFixLevel = new(7, "1810 1812b");
        m.Criteria = new ProjectCriteria { Code = Reacao.Codes.Nbr.Nbr8681.Edition2025.Id, Level = CriteriaLevel.Basic };
        m.AddAssistantEntry(new AssistantEntry(new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc), "Claude", "abc123", "pôr carga", [new("nó 1", "—", "F = (0; 0; -5) kN")]));
        m.AddView(new ModelView("Cobertura", ModelViewKind.Plan));
        m.Stairs = [new StairRun(1, new(0, 0, 0), new(0, 4, 2), 1.2, 12, 0.12) { Name = "E1", OnGround = true }];
        m.LoadCases[0].Add(new StairLoad(1, 1, 0));
        m.LoadCases[0].Add(new PlatePressure(plate.Id, 0) { Gradient = 9, Surface = 3 });
        m.LoadCases[0].Add(new PanelLoad(panel.Id, -0.3, LoadDirection.LocalZ)
        {
            Bands = new PanelLoadBands(new Vector3(1, 0, 0), [new PanelLoadBand(0, -0.5), new PanelLoadBand(5, -0.2)], -0.35),
        });
        m.AddUnderlay(new ModelUnderlay("C:/obra/arq.dwg", 0.01, [100, 200], [0, 0, 3]));

        // Casca, sólido e vínculos num canto afastado, para não mexer na estrutura do exemplo.
        var id = m.Nodes.Max(n => n.Id);
        Node N(double x, double y, double z) => m.AddNode(++id, x, y, z);
        var concrete = new Material("C30", 27e6, 25) { Kind = MaterialKind.CastInPlaceConcrete, Fck = 30e3, Grade = "C30" };
        var s = new[] { N(100, 0, 0), N(101, 0, 0), N(101, 1, 0), N(100, 1, 0) };
        m.AddShell(new ShellElement(1, s[0], s[1], s[2], s[3], 0.1, concrete));
        var up = s.Select(n => N(n.X, n.Y, 1)).ToArray();
        m.AddSolid(new SolidElement(1, [.. s, .. up], concrete));
        m.AddDiaphragm("D", s[0], s[1], s[2]);
        m.AddRigidBody("R", up[0], up[1]);
        m.AddEqualConstraint("E", [true, true, false, false, false, false], up[2], up[3]);
        return m;
    }
}
