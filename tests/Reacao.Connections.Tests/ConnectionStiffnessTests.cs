using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Rigidez inicial pelo método dos componentes, EN 1993-1-8:2005, 6.3 e Tabela 6.11, em forma fechada: IPE 300 em
/// chapa de extremidade rente de 15 mm na mesa do HE 200 B, 2 × 2 parafusos de 20 mm, gabarito 90 mm, linhas a 150 mm.
/// </summary>
public class ConnectionStiffnessTests
{
    private const double E = 2.0e8; // kN/m²

    private static StructuralModel Model(SteelConnection c)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.A36.ToCoreMaterial() with { ElasticModulus = E };
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.European.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("HE 200 B"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("IPE 300"), steel));
        model.Connections = new[] { c };
        return model;
    }

    private static EndPlateConnection Flush(double height = 0.300, double thickness = 0.015) => new(
        1, 1, 1, 2, SupportFace.ColumnFlange,
        new ConnectionPlate(thickness, 0.150, height, "ASTM A36"),
        new BoltGroup(0.020, "ASTM F3125 A325", 2, 2, 0.150, 0.090, 0.075, 0.030),
        new FilletWeld(0.008, 0.150, 485e3),
        new FilletWeld(0.005, 0.250, 485e3));

    [Fact]
    public void Chapa_rente_pelo_metodo_dos_componentes()
    {
        var c = Flush();
        var (s, problem) = ConnectionStiffness.Initial(Model(c), c);
        Assert.Null(problem);

        // IPE 300: d 300, t_f 10,7, t_w 7,1. HE 200 B: h 200, b 200, t_w 9, t_f 15, r 18 (mm).
        // Linha de cima a (300 − 150)/2 = 75 mm do topo: z = 300 − 75 − 5,35 = 219,65 mm.
        const double z = 0.21965;
        var a = 2 * 0.2 * 0.015 + 0.17 * 0.009 + (4 - Math.PI) * 0.018 * 0.018;
        var avc = a - 2 * 0.2 * 0.015 + (0.009 + 0.036) * 0.015;
        const double dc = 0.2 - 2 * (0.015 + 0.018);
        const double mc = (0.09 - 0.009) / 2 - 0.8 * 0.018, ec = (0.2 - 0.09) / 2;
        var leffc = Math.Min(2 * Math.PI * mc, 4 * mc + 1.25 * ec);
        const double mp = (0.09 - 0.0071) / 2 - 0.8 * 0.005, ep = (0.15 - 0.09) / 2;
        var leffp = Math.Min(2 * Math.PI * mp, 4 * mp + 1.25 * ep);
        const double beff = 0.0107 + 2 * 0.008 + 5 * (0.015 + 0.018) + 0.015;
        var k1 = 0.38 * avc / z;
        var k2 = 0.7 * beff * 0.009 / dc;
        var k3 = 0.7 * leffc * 0.009 / dc;
        var k4 = 0.9 * leffc * Math.Pow(0.015, 3) / Math.Pow(mc, 3);
        var k5 = 0.9 * leffp * Math.Pow(0.015, 3) / Math.Pow(mp, 3);
        var k10 = 1.6 * 0.75 * Math.PI * 0.0004 / 4 / (0.015 + 0.015 + 0.008 + 0.015);
        var expected = E * z * z / (1 / k1 + 1 / k2 + 1 / k3 + 1 / k4 + 1 / k5 + 1 / k10);
        Assert.Equal(expected, s!.Value, 1e-6 * expected);

        // Ordem de grandeza: semirrígida para um vão de 6 m (entre 0,5·E·I_b/L_b e 25·E·I_b/L_b, 5.2.2.5).
        const double ib = 8356e-8; // IPE 300, m⁴
        Assert.InRange(s.Value, 0.5 * E * ib / 6, 25 * E * ib / 6);
    }

    [Fact]
    public void Ligacoes_flexiveis_viram_rotula()
    {
        var low = Flush(0.250);
        Assert.Equal(ConnectionStiffness.Flexible, ConnectionStiffness.Initial(Model(low), low).Problem);
        var model = Model(Flush());
        var angles = ConnectionDefaults.DoubleAngle(model, 2, 1, 1, 2);
        Assert.Equal(ConnectionStiffness.Flexible, ConnectionStiffness.Initial(model, angles).Problem);
        Assert.Null(ConnectionStiffness.Initial(model, angles).Initial);
    }

    /// <summary>
    /// Ponta rotulada com chapa que escoa antes do parafuso (EN 1993-1-8:2005, 6.4.2(2)): t ≤ 0,36·d·√(f_ub/f_y) =
    /// 0,36·20·√(825/250) = 13,08 mm. A de 12,5 mm gira como rótula; a de 15 mm, ou a viga engastada, continua com a mola.
    /// </summary>
    [Theory]
    [InlineData(0.0125, true, true)]
    [InlineData(0.015, true, false)]
    [InlineData(0.0125, false, false)]
    public void Chapa_rente_ductil_em_ponta_rotulada_nao_vira_mola(double thickness, bool pinned, bool flexible)
    {
        var c = Flush(thickness: thickness);
        var model = Model(c);
        if (pinned)
        {
            var b = model.GetMember(2);
            model.ReplaceMember(new Member(2, b.Start, b.End, b.Section, b.Material) { ConnectionAtStart = new EndConnection(My: 0, Mz: 0) });
        }

        var (s, problem) = ConnectionStiffness.Initial(model, c);
        Assert.Equal(flexible, s is null);
        Assert.Equal(flexible ? ConnectionStiffness.Flexible : null, problem);
    }
}
