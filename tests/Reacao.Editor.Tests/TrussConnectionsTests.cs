using Vector3 = System.Numerics.Vector3;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Treliças Howe, Pratt e Warren do gerador (vão de 16 m, 8 painéis, 2 m no meio), apoiadas no topo de pilares W 250 de
/// 6 m, com a cobertura carregada: a geração de ligações com emendas liga todas as barras em todos os nós (nós, canto em
/// chapa de nó, montante sobre a chapa de topo do pilar, banzo emendado no meio por passar de 12 m), sem colisão. A
/// treliça de cantoneiras passa em todas as verificações; a de tubo tem diagonais rasas fora do domínio da EN 1993-1-8.
/// </summary>
public class TrussConnectionsTests
{
    public static TheoryData<string, bool, double> Cases()
    {
        var d = new TheoryData<string, bool, double>();
        foreach (var p in new[] { "Pratt", "Howe", "Warren" })
        {
            foreach (var tube in new[] { false, true })
            {
                foreach (var h in new[] { 0.0, 1.0 })
                {
                    d.Add(p, tube, h);
                }
            }
        }

        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Trelica_sai_toda_ligada(string pattern, bool tube, double endHeight)
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var (chord, web) = tube ? (Find("Tubo Ø 114,30 x 4,75"), Find("Tubo Ø 60,30 x 3,00")) : (Twin("L 63,50 x 6,35"), Find("L 50,80 x 4,76"));
        var doc = GeneratorEdits.Truss(new Scene.Vec3(0, 0, 6), Enum.Parse<TrussPattern>(pattern), 16, 8, endHeight, 2.0, false, chord, web, steel)
            .Apply(ModelBridge.FromModel(new StructuralModel(ModelSpace.PlaneXZ)));
        var model = ModelBridge.ToModel(doc with { Supports = doc.Supports.Clear() });
        var id = model.Members.Max(x => x.Id);
        foreach (var x in new[] { 0.0, 16.0 })
        {
            var top = model.Nodes.First(n => Math.Abs(n.X - x) < 1e-6 && Math.Abs(n.Z - 6) < 1e-6);
            var foot = model.AddNode(model.Nodes.Max(n => n.Id) + 1, x, 0, 0);
            model.AddMember(new Member(++id, foot, top, Find("W 250 x 25,3"), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
            model.AddSupport(Support.Fixed(foot));
        }

        var q = model.AddLoadCase(new LoadCase("Q"));
        foreach (var m in model.Members.Where(m => m.Design?.Role == MemberRole.Beam && m.Start.Z + m.End.Z > 12 + 1e-6))
        {
            q.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -3));
        }

        model.AddCombination(new LoadCombination("ELU", [(model.AddLoadCase(new LoadCase("G", includeSelfWeight: true)), 1.25), (q, 1.5)]) { Kind = CombinationKind.UltimateNormal });
        var analysed = ModelBridge.FromModel(model);
        var forces = new ResultDesignForces(AnalysisRunner.Run(analysed, 1, TestContext.Current.CancellationToken));
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(false, false), forces, splices: true);
        model.Connections = made.Connections;

        // Cada barra em cada nó está numa ligação, ou segue (banzo contínuo, até 20° de dobra) por uma que está.
        var covered = made.Connections.SelectMany(c => new[] { c.SupportingMember, c.SupportedMember }.Concat((c as GenericConnection)?.OtherMembers ?? []).Select(m => (c.Node, m))).ToHashSet();
        foreach (var n in model.Nodes.Where(n => n.Z > 0))
        {
            var at = model.Members.Where(m => m.Start.Id == n.Id || m.End.Id == n.Id).ToList();
            Vector3 Dir(Member m)
            {
                var (a, b) = m.Start.Id == n.Id ? (m.Start, m.End) : (m.End, m.Start);
                return Vector3.Normalize(new Vector3((float)(b.X - a.X), (float)(b.Y - a.Y), (float)(b.Z - a.Z)));
            }

            Assert.All(at, m => Assert.True(covered.Contains((n.Id, m.Id))
                || at.Any(o => o != m && o.Section.Name == m.Section.Name && Vector3.Dot(Dir(o), Dir(m)) < -Math.Cos(BracingTemplates.Kink) && covered.Contains((n.Id, o.Id))),
                $"barra {m.Id} sem ligação no nó {n.Id}"));
        }

        Assert.Empty(ConnectionInterference.Find(model));
        var generic = made.Connections.OfType<GenericConnection>().ToList();
        Assert.Equal(endHeight > 0 ? 2 : 0, generic.Count(c => c.Template == nameof(BracingTemplates.TubeCap)));
        // Banzo de 16 m: emenda no meio (tubo soldado de topo; cantoneira na chapa de nó com as duas pontas).
        Assert.Contains(generic, c => tube ? BracingTemplates.SplicedChord(model, c) is not null || c.Template == nameof(BracingTemplates.Crossing)
            : c.Template == nameof(BracingTemplates.Crossing) && new[] { c.SupportingMember, c.SupportedMember }.Concat(c.OtherMembers ?? [])
                .Count(m => model.Members.First(x => x.Id == m).Section.Name == chord.Name) == 2);
        var checks = ConnectionChecks.Run(model, forces);
        Assert.All(checks, r => Assert.Null(r.Problem));
        if (!tube)
        {
            Assert.All(checks, r => Assert.True(r.Trail!.Verdict!.Ok, $"ligação {r.Connection.Id}: {r.Trail.Verdict.Utilization:0.00}"));
        }
    }

    private static Section Find(string designation) => ProfileCatalogs.FindAll(designation).First().ToCoreSection();

    /// <summary>Duas cantoneiras costas com costas, 8 mm entre elas, com chapas de travejamento.</summary>
    private static Section Twin(string designation)
    {
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c.Name, p))).First(x => x.p.Designation == designation);
        var s = new CompositeSection(p, CompositeArrangement.DoubleTee, CompositeConnection.BattenPlates, new CompositeData { Separation = 0.008 }).ToCoreSection();
        return s with
        {
            Name = "2" + designation,
            Profile = new CatalogReference(catalog, designation) { Arrangement = nameof(CompositeArrangement.DoubleTee), Connection = nameof(CompositeConnection.BattenPlates) },
        };
    }
}
