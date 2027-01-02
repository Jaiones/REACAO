using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// A geometria dos modelos prontos e das ligações geradas, medida no sólido das peças (<see cref="ConnectionSolidAudit"/>).
/// Defeito novo derruba o teste. O que já se sabe que falha está em <see cref="Known"/>, com a causa; quem corrigir tira a
/// linha dali, senão o teste também acusa.
/// </summary>
public class ConnectionSolidAuditTests
{
    private const string SeatPastEnd = "na ponta da tesoura, a chapa vai no dorso da alma da terça, que fica para fora do fim da tesoura: a solda não encosta";
    private const string ChordRoll = "banzo de cima com as abas para fora: a diagonal atravessa a alma, e não há aba onde soldar";
    private const string FlushPurlin = "terça na altura do eixo da tesoura (o desenho da mão-francesa supõe isso): a chapa da mesa inferior, com 80 mm, sobe 4 mm na mesa de baixo da terça (limitação)";
    private const string Skewed = "diagonal a 34° do pilar: as mesas do toco fazem 56° e 124° com a face, fora dos 60° a 120° do filete (limitação)";

    /// <summary>Estrutura | modelo pronto | tipo de defeito, e a causa.</summary>
    private static readonly Dictionary<string, string> Known = new()
    {
        ["treliça de U | ChannelJoint | solda"] = ChordRoll,
        ["treliça de U | ChannelJoint | peças se cruzam"] = ChordRoll,
        ["mão-francesa | Cleat | solda"] = SeatPastEnd,
        ["toco da diagonal I | IStub | solda"] = Skewed,
        ["mão-francesa | FlyBrace | peças se cruzam"] = FlushPurlin,
    };

    private static readonly Material Steel = SteelGrades.MR250.ToCoreMaterial();

    private static Section P(string designation) => ProfileCatalogs.FindAll(designation).First().ToCoreSection();

    private static IReadOnlyList<SteelConnection> Made(StructuralModel m, bool welded, bool rigid, IDesignForces? forces = null) =>
        ConnectionGenerator.GeneratePreferred(m, new ConnectionPreference(welded, rigid), forces, splices: true).Connections;

    /// <summary>Pilar de canto com a longarina em perfil I chegando pelo lado da alma dele, por fora de y &lt; 0.</summary>
    private static StructuralModel Corner(Section column, Section girt)
    {
        var m = new StructuralModel();
        var (foot, node, top) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 3), m.AddNode(3, 0, 0, 6));
        var turn = Math.Abs(new Member(1, foot, node, column, Steel).LocalAxes()[column.AxisOnLocalY == SectionAxis.Y ? 1 : 2, 0]) > 0.9 ? 0 : Math.PI / 2;
        m.AddMember(new Member(1, foot, node, column, Steel) { RollAngle = turn });
        m.AddMember(new Member(2, node, top, column, Steel) { RollAngle = turn });
        m.AddMember(new Member(3, node, m.AddNode(4, 5, 0, 3), girt, Steel) { Design = new MemberDesign { Role = MemberRole.Purlin }, RollAngle = Math.PI / 2 });
        m.AddMember(new Member(4, m.AddNode(5, 0, 10, 0), m.AddNode(6, 0, 10, 6), column, Steel));
        return m;
    }

    /// <summary>Terça contínua sobre o apoio (viga I, ou banzo U deitado de abas para baixo) ao longo de y.</summary>
    /// <summary>Terça sobre a tesoura; com <paramref name="ridge"/>, só a água que começa no nó (a cumeeira).</summary>
    private static StructuralModel Purlin(Section support, Section purlin, double roll, bool ridge = false)
    {
        var m = new StructuralModel();
        var node = m.AddNode(1, 0, 0, 6);
        if (!ridge)
        {
            m.AddMember(new Member(1, m.AddNode(2, -3, 0, 6), node, support, Steel) { Design = new MemberDesign { Role = MemberRole.Beam }, RollAngle = roll });
        }

        m.AddMember(new Member(2, node, m.AddNode(3, 3, 0, 6), support, Steel) { Design = new MemberDesign { Role = MemberRole.Beam }, RollAngle = roll });
        m.AddMember(new Member(3, m.AddNode(4, 0, -5, 6), node, purlin, Steel) { Design = new MemberDesign { Role = MemberRole.Purlin } });
        m.AddMember(new Member(4, node, m.AddNode(5, 0, 5, 6), purlin, Steel) { Design = new MemberDesign { Role = MemberRole.Purlin } });
        return m;
    }

    /// <summary>Terça de dois Ue pelas almas (a da cumeeira do galpão IBLab): seção simétrica, sem dorso de um lado só.</summary>
    private static Section DoubleUe()
    {
        var (catalog, profile) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p))).First(x => x.p.Designation == "Ue 150 x 60 x 20 x 2,00");
        return new CompositeSection(profile, CompositeArrangement.DoubleI, CompositeConnection.Welded, new CompositeData()).ToCoreSection() with
        {
            Profile = new CatalogReference(catalog.Name, profile.Designation) { Arrangement = nameof(CompositeArrangement.DoubleI), Connection = nameof(CompositeConnection.Welded) },
        };
    }

    /// <summary>Longarina de escada que sobe do apoio no chão.</summary>
    private static StructuralModel Stair()
    {
        var m = new StructuralModel();
        var foot = m.AddNode(1, 0, 0, 0);
        m.AddSupport(new Support(foot, [true, true, true, false, false, false]));
        m.AddMember(new Member(1, foot, m.AddNode(2, 1.6, 0, 1), P("W 150 x 13"), Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        return m;
    }

    private static IEnumerable<(string Name, StructuralModel Model, IEnumerable<SteelConnection> Connections)> Cases()
    {
        foreach (var (name, make, face) in new (string, Func<StructuralModel>, SupportFace)[]
        {
            ("pilar contínuo", ConnectionGeneratorTests.Model, SupportFace.ColumnFlange),
            ("topo do pilar", () => ClassicTemplatesTests.Top(), SupportFace.ColumnFlange),
        })
        {
            var m = make();
            yield return (name, m, ClassicTemplates.Options(m, 1, 1, 1, 2, face).Select(o => o.Connection)
                .Concat(ConnectionLibrary.Options(m, 1, 1, 1, 2, face).Where(o => o.Connection is not null).Select(o => o.Connection!)));
        }

        var stair = Stair();
        yield return ("pé de escada", stair, Made(stair, false, false));

        foreach (var (welded, rigid) in new[] { (false, false), (false, true), (true, false), (true, true) })
        {
            foreach (var (name, make) in new (string, Func<StructuralModel>)[]
            {
                ("pórtico inclinado", ClassicTemplatesTests.Portal),
                ("viga quebrada", ClassicTemplatesTests.Cranked),
                ("vigas dos dois lados", ClassicTemplatesTests.TwoSidesModel),
                ("prédio de aço", () => SteelBuildingTests.Building()),
                ("treliça de U", () => ChannelTrussTests.Truss()),
                ("diagonal de cantoneira", () => BracingDesignTests.Frame(P("L 63,50 x 6,35"), new MemberDesign { Role = MemberRole.Brace })),
                ("diagonal de tubo", () => BracingDesignTests.Frame(P("Tubo Ø 101,60 x 4,25"), new MemberDesign { Role = MemberRole.Brace })),
                ("terça sobre viga I", () => Purlin(P("VS 450 x 51"), P("Ue 200 x 75 x 20 x 2,00"), 0)),
                ("longarina I na alma do pilar", () => Corner(P("W 310 x 38,7"), P("W 150 x 22,5"))),
                ("terça I sobre banzo de tubo", () => Purlin(P("Tubo Ø 114,30 x 4,25"), P("W 150 x 22,5"), 0)),
                ("terça sobre banzo U", () => Purlin(ProfileCatalogs.FindAll("U 150 x 50 x 4,75").First().ToCoreSection(BendingAxis.Y), P("Ue 200 x 75 x 20 x 2,00"), Math.PI)),
                ("terça dupla na cumeeira", () => Purlin(ProfileCatalogs.FindAll("U 150 x 50 x 4,75").First().ToCoreSection(BendingAxis.Y), DoubleUe(), Math.PI, ridge: true)),
            })
            {
                var m = make();
                yield return (name, m, Made(m, welded, rigid));
            }
        }

        foreach (var (name, web) in new[] { ("tesoura de 2L", TrussConnectionTests.Twin("L 63,50 x 6,35")), ("tesoura de 2L pelos vértices", TrussConnectionTests.Vertex("L 50,80 x 6,35")) })
        {
            var (truss, trussForces) = TrussConnectionTests.Pratt(web);
            yield return (name, truss, ConnectionGenerator.GeneratePreferred(truss, new ConnectionPreference(), trussForces).Connections);
        }

        var stub = BracingDesignTests.Frame(P("W 200 x 26,6"), new MemberDesign { Role = MemberRole.Brace });
        yield return ("toco da diagonal I", stub, [BracingTemplates.IStub(stub, 1, 1, 3, 1, BracingTemplates.IStubDefault(stub, 3))]);

        var (knot, axial) = TubeTrussTests.KNode("Tubo 100 x 100 x 4,75", "Tubo 50 x 50 x 3,00", 30);
        yield return ("nó de tubo quadrado", knot, BracingTemplates.Generate(knot, new ConnectionPreference(), axial).Connections);

        // Montante de tubo sobre pilar W 250 que termina no nó.
        var cap = new StructuralModel();
        var top = cap.AddNode(1, 0, 0, 4);
        cap.AddMember(new Member(1, cap.AddNode(2, 0, 0, 0), top, P("W 250 x 32,7"), Steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        cap.AddMember(new Member(2, top, cap.AddNode(3, 0, 0, 5), P("Tubo 100 x 100 x 4,75"), Steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var layout = TubeCapDesign.Size(BracingDesign.Footprint(cap.GetMember(1))!, BracingDesign.Section(cap.GetMember(2))!, 20, 20, 5);
        yield return ("chapa de topo", cap, [BracingTemplates.TubeCap(cap, 1, 1, 1, 2, layout)]);

        var shed = FlyBraceTests.Shed();
        yield return ("mão-francesa", shed, Made(shed, false, false, new FlyBraceTests.Hogging(-20)));
    }

    [Fact]
    public void Soldas_parafusos_e_pecas_batem_com_o_solido()
    {
        var bad = new Dictionary<string, string>();
        foreach (var (name, model, connections) in Cases())
        {
            var all = connections.Select(c => c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c)).ToList();
            // Os cortes de uma ligação valem para as outras do nó.
            model.Connections = [.. all.DistinctBy(c => c.Id)];
            foreach (var c in all)
            {
                foreach (var f in ConnectionSolidAudit.Check(model, c).Where(f => f.Kind != "solda" || f.Found < 0.95 * f.Declared))
                {
                    bad.TryAdd($"{name} | {c.Template ?? "clássica"} | {f.Kind}", $"{f.Where}: {f.Found:0.0} de {f.Declared:0.0} mm");
                    if (Environment.GetEnvironmentVariable("REACAO_SOLID_DUMP") is { } dump) File.AppendAllText(dump, $"{name} | {c.Template ?? "clássica"} | {c.Id} | {f.Kind} | {f.Where}: {f.Found:0.0} de {f.Declared:0.0} mm\n");
                }
            }
        }

        Assert.True(bad.Keys.ToHashSet().SetEquals(Known.Keys), "Novos:\n" + string.Join("\n", bad.Where(b => !Known.ContainsKey(b.Key)).Select(b => $"{b.Key}  ({b.Value})"))
            + "\nJá não falham (tirar da lista):\n" + string.Join("\n", Known.Keys.Except(bad.Keys)));
    }
}
