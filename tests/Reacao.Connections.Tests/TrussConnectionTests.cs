using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Treliça em cantoneira dupla (2L costas com costas): cartela entre as cantoneiras, banzo no pilar e terça no banzo.</summary>
public class TrussConnectionTests
{
    private static CatalogProfile P(string d) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == d);

    internal static Section Twin(string d)
    {
        var s = new CompositeSection(P(d), CompositeArrangement.DoubleTee, Reacao.Catalogs.Profiles.CompositeConnection.BattenPlates, new CompositeData { Separation = 0.008 }).ToCoreSection();
        var catalog = ProfileCatalogs.All.First(c => c.Profiles.Any(p => p.Designation == d)).Name;
        return s with { Name = "2" + d, Profile = new CatalogReference(catalog, d) { Arrangement = nameof(CompositeArrangement.DoubleTee) } };
    }

    /// <summary>
    /// 2L 63,5 x 6,35 numa cartela de 8 mm, 3 parafusos de 16 mm (p = 50, e = 30 mm), 120 kN de tração. A cartela fica entre
    /// as cantoneiras: cada parafuso em corte duplo (o dobro da resistência de um plano, 6.3.3.2), pressão de contato em
    /// cada cantoneira com metade da força do parafuso, rasgamento de cada aba com metade da tração (6.5.6), e a cartela
    /// comprimida como elemento centrado (K = 1,2, BracingDesign.WhitmoreK).
    /// </summary>
    [Fact]
    public void Cantoneira_dupla_trabalha_em_corte_duplo_com_metade_em_cada_aba()
    {
        var member = new Member(1, new Node(1, 0, 0, 0), new Node(2, 3, 0, 0), Twin("L 63,50 x 6,35"), SteelGrades.MR250.ToCoreMaterial());
        var s = BracingDesign.Section(member)!;
        Assert.Equal(BraceShape.DoubleAngle, s.Shape);
        Assert.Equal(0.0635, s.Width, 9);
        Assert.Equal(member.Section.Area, s.Area, 12);

        var l = new BraceLayout(3, 0.016, 0.05, 0.03, 0.008, 0, 0, 0.006);
        var g = new BraceGeometry(0.05, 0.08, 0.2, 0.05, 0.3, 0.2, 0.3, 0.05);
        var trail = BracingDesign.Check(s, l, g, "MR250", 120, 60).All().ToList();
        var bolt = ConnectionMaterials.Bolt(BracingDesign.Grade);
        Assert.Equal(Nbr8800Connections.BoltShear(0.016, bolt, true, 2).Resistance, trail.Single(x => x.Title == "Parafuso, corte duplo").Value, 6);
        Assert.Equal(2 * Nbr8800Connections.BoltShear(0.016, bolt, true, 1).Resistance, trail.Single(x => x.Title == "Parafuso, corte duplo").Value, 6);
        Assert.Contains(trail, x => x.Title == "Pressão de contato em cada cantoneira");
        var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(0.016, HoleKind.Standard).Width);
        var gv = (0.03 + 2 * 0.05) * 0.00635;
        var block = Nbr8800Connections.BlockShear(gv, gv - 2.5 * hole * 0.00635, (0.0635 / 2 - hole / 2) * 0.00635, ConnectionMaterials.Steel("MR250"), force: 60);
        Assert.Equal(block.Trail.Verdict!.Utilization, trail.Single(x => x.Title == "Colapso por rasgamento de cada aba").Verdict!.Utilization, 9);
        Assert.Contains(trail, x => x.Title == "Cartela à compressão (Whitmore, K = 1,2)");
    }

    private sealed class Axial(double n, ISet<int>? light = null) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true), new DesignCombination("ELU2", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var f = (combination == "ELU1" ? n : -n / 2) * (light?.Contains(memberId) == true ? 0.05 : 1);
            return new[] { new SectionForces(0, f, 0, 0, 0, 0, 0), new SectionForces(1, f, 0, 0, 0, 0, 0) };
        }
    }

    /// <summary>
    /// Tesoura Pratt de 6 m em 2L (4 painéis, 1 m de altura) sobre dois pilares W 250, com terças U enrijecido nos nós do
    /// banzo de cima. Toda ponta de barra que não continua ganha ligação: diagonais e montantes na cartela entre as
    /// cantoneiras do banzo (chapa centrada no plano da treliça), banzos na cartela do pilar, terças na chapa de apoio
    /// sobre o banzo. Nada se cruza e as verificações passam.
    /// </summary>
    [Fact]
    public void Tesoura_em_cantoneira_dupla_sai_toda_ligada() => AllLinked(Twin("L 63,50 x 6,35"));

    /// <summary>2L pelos vértices, com a cartela de 9,5 mm entre os vértices (Pinheiro, cap. 11, fig. 11.32).</summary>
    internal static Section Vertex(string d)
    {
        var s = new CompositeSection(P(d), CompositeArrangement.DoubleVertex, Reacao.Catalogs.Profiles.CompositeConnection.BattenPlates, new CompositeData { Separation = 9.52 }).ToCoreSection();
        var catalog = ProfileCatalogs.All.First(c => c.Profiles.Any(p => p.Designation == d)).Name;
        return s with { Name = "2" + d + " vértices", Profile = new CatalogReference(catalog, d) { Arrangement = nameof(CompositeArrangement.DoubleVertex), Data = new Dictionary<string, double> { ["Separation"] = 9.52 } } };
    }

    /// <summary>A mesma tesoura com montantes e diagonais de 2L pelos vértices: soldados na cartela, toda ligada e atendendo.</summary>
    [Fact]
    public void Tesoura_com_2L_pelos_vertices_sai_toda_ligada() => AllLinked(Vertex("L 50,80 x 6,35"));

    internal static (StructuralModel Model, IDesignForces Forces) Pratt(Section web)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var (chord, column) = (Twin("L 76,20 x 6,35"), P("W 250 x 25,3").ToCoreSection());
        var purlin = P("Ue 150 x 60 x 20 x 2,25").ToCoreSection();
        var (id, nid) = (1, 1);
        Node N(double x, double y, double z) => model.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) + Math.Abs(n.Y - y) + Math.Abs(n.Z - z) < 1e-9) ?? model.AddNode(nid++, x, y, z);
        void Bar(double x0, double z0, double x1, double z1, Section s, MemberRole role, double y0 = 0, double y1 = 0) =>
            model.AddMember(new Member(id++, N(x0, y0, z0), N(x1, y1, z1), s, steel) { Design = new MemberDesign { Role = role } });
        for (var i = 0; i < 4; i++)
        {
            Bar(1.5 * i, 4, 1.5 * (i + 1), 4, chord, MemberRole.Beam);
            Bar(1.5 * i, 5, 1.5 * (i + 1), 5, chord, MemberRole.Beam);
        }

        foreach (var x in new[] { 1.5, 3, 4.5 })
        {
            Bar(x, 4, x, 5, web, MemberRole.Brace);
        }

        Bar(0, 5, 1.5, 4, web, MemberRole.Brace);
        Bar(1.5, 5, 3, 4, web, MemberRole.Brace);
        Bar(4.5, 5, 3, 4, web, MemberRole.Brace);
        Bar(6, 5, 4.5, 4, web, MemberRole.Brace);
        foreach (var x in new[] { 0.0, 6 })
        {
            Bar(x, 0, x, 4, column, MemberRole.Column);
            Bar(x, 4, x, 5, column, MemberRole.Column);
            model.AddSupport(Support.Pinned(N(x, 0, 0)));
        }

        foreach (var x in new[] { 1.5, 3, 4.5 })
        {
            Bar(x, 5, x, 5, purlin, MemberRole.Purlin, 0, 5);
        }

        return (model, new Axial(40, model.Members.Where(m => m.Design?.Role == MemberRole.Purlin).Select(m => m.Id).ToHashSet())); // terça com 2 kN
    }

    private static void AllLinked(Section web)
    {
        var (model, forces) = Pratt(web);
        var chord = model.Members.First().Section;
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), forces);
        model.Connections = made.Connections;
        var linked = made.Connections.SelectMany(c => new[] { c.SupportedMember, c.SupportingMember }.Concat((c as GenericConnection)?.OtherMembers ?? []).Select(m => (c.Node, m))).ToHashSet();
        foreach (var m in model.Members.Where(m => m.Design?.Role != MemberRole.Column))
        {
            foreach (var end in new[] { m.Start, m.End }.Where(n => n.Z > 0.1 && !(m.Design?.Role == MemberRole.Purlin && n.Y > 1)))
            {
                var continues = model.Members.Any(o => o != m && o.Section.Name == m.Section.Name && (o.Start == end || o.End == end)
                    && Math.Abs(Math.Abs((o.End.X - o.Start.X) * (m.End.X - m.Start.X) + (o.End.Z - o.Start.Z) * (m.End.Z - m.Start.Z))
                        - o.Length * m.Length) < 1e-6);
                Assert.True(continues || linked.Contains((end.Id, m.Id)), $"barra {m.Id} sem ligação no nó {end.Id}");
            }
        }

        // Cartela de diagonal centrada no plano da treliça: as faces ficam a ±t/2 de y = 0.
        var inside = made.Connections.OfType<GenericConnection>().First(c => c.Template == nameof(BracingTemplates.Gusset) && model.Members.First(m => m.Id == c.SupportingMember).Section.Name == chord.Name);
        var plate = ConnectionGeometry.Plates(model, inside).First(p => p.Part == 2);
        var t = inside.Operations.OfType<PlateOperation>().First(p => p.Id == 2).Thickness;
        Assert.All(plate.Faces.SelectMany(f => f), v => Assert.Equal(t / 2, Math.Abs(v.Y), 6));

        Assert.Empty(ConnectionInterference.Find(model));
        Assert.All(ConnectionChecks.Run(model, forces), r => Assert.True(r.Problem is null && r.Trail!.Verdict!.Ok, $"ligação {r.Connection.Id}: {r.Problem}"));
    }
    /// <summary>
    /// Duas tesouras Pratt de 6 m em 2L lado a lado, com o pilar do meio seguindo pelo nó do banzo de baixo (galpão de
    /// naves): o banzo de baixo em linha dos dois lados termina na face do pilar e cada lado vai para a cartela do pilar,
    /// em vez de ser tomado como banzo contínuo e ficar sem ligação.
    /// </summary>
    [Fact]
    public void Banzo_em_linha_dos_dois_lados_do_pilar_continuo_vai_para_a_cartela()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var (chord, web, column) = (Twin("L 76,20 x 6,35"), Twin("L 63,50 x 6,35"), P("W 250 x 25,3").ToCoreSection());
        var (id, nid) = (1, 1);
        Node N(double x, double z) => model.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) + Math.Abs(n.Z - z) < 1e-9) ?? model.AddNode(nid++, x, 0, z);
        Member Bar(double x0, double z0, double x1, double z1, Section s, MemberRole role) =>
            model.AddMember(new Member(id++, N(x0, z0), N(x1, z1), s, steel) { Design = new MemberDesign { Role = role } });
        foreach (var o in new[] { 0.0, 6 })
        {
            for (var i = 0; i < 4; i++)
            {
                Bar(o + 1.5 * i, 4, o + 1.5 * (i + 1), 4, chord, MemberRole.Beam);
                Bar(o + 1.5 * i, 5, o + 1.5 * (i + 1), 5, chord, MemberRole.Beam);
            }

            foreach (var x in new[] { 1.5, 3, 4.5 })
            {
                Bar(o + x, 4, o + x, 5, web, MemberRole.Brace);
            }

            Bar(o, 5, o + 1.5, 4, web, MemberRole.Brace);
            Bar(o + 1.5, 5, o + 3, 4, web, MemberRole.Brace);
            Bar(o + 4.5, 5, o + 3, 4, web, MemberRole.Brace);
            Bar(o + 6, 5, o + 4.5, 4, web, MemberRole.Brace);
        }

        foreach (var x in new[] { 0.0, 6, 12 })
        {
            Bar(x, 0, x, 4, column, MemberRole.Column);
            Bar(x, 4, x, 5, column, MemberRole.Column);
            model.AddSupport(Support.Pinned(N(x, 0)));
        }

        var forces = new Axial(40, new HashSet<int>());
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), forces);
        model.Connections = made.Connections;
        var middle = N(6, 4);
        var linked = made.Connections.Where(c => c.Node == middle.Id)
            .SelectMany(c => new[] { c.SupportedMember, c.SupportingMember }.Concat((c as GenericConnection)?.OtherMembers ?? [])).ToHashSet();
        var bottom = model.Members.Where(m => m.Section.Name == chord.Name && (m.Start == middle || m.End == middle)).ToList();
        Assert.Equal(2, bottom.Count);
        Assert.All(bottom, m => Assert.Contains(m.Id, linked));
        Assert.Empty(ConnectionInterference.Find(model));
    }
}
