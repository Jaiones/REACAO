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
/// Viga articulada no pilar com a diagonal de barra redonda presa nela: a força da diagonal entra na viga e passa ao pilar
/// pela ligação da viga (equilíbrio do nó; Tamboli, Handbook of Structural Steel Connection Design and Details, cap. 2, as
/// forças na interface viga–pilar do contraventamento).
/// </summary>
public class BracedBeamEndTests
{
    private const double Pull = 200, Own = 20;
    private static readonly double Length = Math.Sqrt(6 * 6 + 3.2 * 3.2);

    /// <summary>Diagonal tracionada com 200 kN; a viga traz 20 kN de cortante e equilibra a componente horizontal da diagonal.</summary>
    private sealed class Forces(double moment = 0, double own = Own, double pull = Pull) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => memberId switch
        {
            3 => [new(0, -pull * 6 / Length, 0, own, 0, -moment, 0), new(6, 0, 0, -own, 0, -moment, 0)],
            5 => [new(0, pull, 0, 0, 0, 0, 0), new(Length, pull, 0, 0, 0, 0, 0)],
            _ => [new(0, 0, 0, 0, 0, 0, 0), new(1, 0, 0, 0, 0, 0, 0)],
        };
    }

    private static Section S(string name) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == name).ToCoreSection();

    /// <summary>Pilar contínuo no nó 2, viga na parede (3) e viga do pórtico perpendicular a ela (4), e a diagonal (5) descendo no vão da viga 3.</summary>
    private static StructuralModel Model(string beam, bool rigid = false)
    {
        var (a572, mr250) = (SteelGrades.AR350.ToCoreMaterial(), SteelGrades.MR250.ToCoreMaterial());
        var model = new StructuralModel();
        Node[] n = [model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3.2), model.AddNode(3, 0, 0, 6.4), model.AddNode(4, 0, 6, 3.2), model.AddNode(5, 6, 0, 3.2), model.AddNode(6, 0, 6, 0)];
        var pin = EndConnection.Pinned;
        Member[] members =
        [
            new(1, n[0], n[1], S("W 200 x 41,7"), a572) { Design = new MemberDesign { Role = MemberRole.Column } },
            new(2, n[1], n[2], S("W 200 x 41,7"), a572) { Design = new MemberDesign { Role = MemberRole.Column } },
            new Member(3, n[1], n[3], S(beam), a572) { Design = new MemberDesign { Role = MemberRole.Beam } }.WithConnections(rigid ? EndConnection.Rigid : pin, rigid ? EndConnection.Rigid : pin),
            new Member(4, n[1], n[4], S("W 360 x 44,6"), a572) { Design = new MemberDesign { Role = MemberRole.Beam } }.WithConnections(pin, pin),
            new(5, n[1], n[5], S("Redondo 38,10"), mr250) { Design = new MemberDesign { Role = MemberRole.Brace } },
        ];
        foreach (var m in members)
            model.AddMember(m);
        return model;
    }

    [Fact]
    public void Diagonal_de_parede_vai_na_cartela_e_nao_na_alma_da_viga_perpendicular()
    {
        var brace = Assert.Single(BracingTemplates.Generate(Model("W 360 x 44,6"), new ConnectionPreference(), new Forces()).Connections.OfType<GenericConnection>(), c => c.Node == 2);
        Assert.Equal(nameof(BracingTemplates.Gusset), brace.Template);
        Assert.Equal((3, 5), (brace.SupportingMember, brace.SupportedMember));
    }

    /// <summary>À mão: vertical 20 + 200·3,2/6,8 = 114,1 kN; horizontal −176,5 + 200·6/6,8 = 0.</summary>
    [Fact]
    public void Ligacao_da_viga_leva_a_componente_vertical_da_diagonal_e_nao_a_horizontal()
    {
        var model = Model("W 360 x 44,6");
        var plate = ConnectionDefaults.ShearPlate(model, 1, 2, 1, 3, SupportFace.ColumnWeb);
        var brace = BracingTemplates.Generate(model, new ConnectionPreference(), new Forces(), firstId: 2).Connections.Single(c => c.Node == 2);
        SectionForces End(params SteelConnection[] connections) =>
            ConnectionForces.At(model.WithConnections(connections), new Forces(), plate).Single(e => e.Member == 3).Forces;

        Assert.Equal((-Pull * 6 / Length, Own), (End(plate).N, End(plate).Vz));
        var through = End(plate, brace);
        Assert.Equal(0, through.N, 6);
        Assert.Equal(Own + Pull * 3.2 / Length, through.Vz, 6);
        var check = ConnectionChecks.Run(model.WithConnections([plate, brace]), new Forces()).Single(r => r.Connection.Id == 1);
        Assert.Equal(Own + Pull * 3.2 / Length, check.Shear, 6);
    }

    /// <summary>A W 150 não tem alma para os parafusos da viga e da diagonal; na W 360, a geração fecha com as duas.</summary>
    [Fact]
    public void Viga_baixa_demais_para_a_diagonal_e_apontada_e_a_alta_atende()
    {
        Assert.Equal([(2, 3)], ConnectionGenerator.OverloadedByBraces(Model("W 150 x 29,8"), new Forces(), new HashSet<int> { 3 }));
        var model = Model("W 360 x 44,6");
        Assert.Empty(ConnectionGenerator.OverloadedByBraces(model, new Forces(), new HashSet<int> { 3 }));
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), new Forces(), nodes: new HashSet<int> { 2 }).Connections;
        Assert.All(ConnectionChecks.Run(model.WithConnections(made), new Forces()).Where(r => r.Connection.SupportedMember is 3 or 5), r => Assert.True(r.Trail?.Verdict?.Ok, r.Problem));
    }

    /// <summary>Na alma da W 150 cabem dois parafusos a 50 mm (3·d_b), e antes nenhum modelo pronto cabia.</summary>
    [Fact]
    public void Chapa_de_cisalhamento_cabe_na_viga_de_150()
    {
        var option = ConnectionLibrary.Options(Model("W 150 x 29,8"), 1, 2, 1, 3, SupportFace.ColumnWeb).Single(o => o.Kind == ConnectionKind.ShearPlate);
        Assert.True(option.Fits, option.Reason);
        Assert.Equal((2, 0.050), (((ShearPlateConnection)option.Connection!).Bolts.Rows, ((ShearPlateConnection)option.Connection).Bolts.Pitch));
    }

    /// <summary>
    /// Viga rígida nas chapas de continuidade: dimensionada só com os esforços da viga, não atendia com a diagonal de 800 kN
    /// (1,21); agora o gerador sobe a escada com a força das duas.
    /// </summary>
    [Fact]
    public void Viga_rigida_com_a_diagonal_e_dimensionada_de_novo()
    {
        var (model, forces) = (Model("W 360 x 44,6", rigid: true), new Forces(70, 30, 800));
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), forces, nodes: new HashSet<int> { 2 }).Connections;
        var beam = ConnectionChecks.Run(model.WithConnections(made), forces).Single(r => r.Connection.SupportedMember == 3);
        Assert.Equal(nameof(ClassicTemplates.WebContinuity), (beam.Connection as GenericConnection)?.Template);
        Assert.True(beam.Trail?.Verdict?.Ok, beam.Problem);
    }
}
