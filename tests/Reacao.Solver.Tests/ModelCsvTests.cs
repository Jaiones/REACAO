using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Modelo em CSV, ida e volta (roteiro 6.3). Um pórtico com barra de treliça, apoio com mola e cargas de vários tipos
/// sai em CSV e volta: o texto escrito de novo é o mesmo, e o solver dá os mesmos deslocamentos nos dois modelos.
/// </summary>
public sealed class ModelCsvTests
{
    private static StructuralModel Frame()
    {
        var m = new StructuralModel();
        var steel = new Material("aço; A572", 2e8, UnitWeight: 78.5, ShearModulus: 7.7e7, ThermalExpansion: 1.2e-5, MassDensity: 7.85);
        var column = new Section("W 200 x 26,6", 3.4e-3, 2.6e-5, 3.3e-6, 6.6e-8, 2.1e-3, 1.1e-3);
        var beam = new Section("W 250 x 32,7", 4.2e-3, 4.9e-5, 4.7e-6, 1.0e-7);
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 0, 3.5);
        m.AddNode(4, 6, 0, 3.5);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(3), column, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(4), column, steel) { RollAngle = 90 });
        m.AddMember(new Member(3, m.GetNode(3), m.GetNode(4), beam, steel) { Modifiers = StiffnessModifiers.Bending(0.8), OffsetAtStart = new Vector3(0.1, 0, 0), OffsetAtEnd = new Vector3(-0.1, 0, 0) });
        m.AddMember(new Member(4, m.GetNode(1), m.GetNode(4), beam, steel, MemberBehavior.Truss));
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        m.AddSupport(new Support(m.GetNode(2), [true, true, true, false, false, false], [0, 0, 0, 1500, 0, 0]));
        var g = m.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent });
        g.Add(new MemberUniformLoad(m.GetMember(3), LoadDirection.GlobalZ, -12.5));
        g.Add(new MemberDistributedLoad(m.GetMember(1), LoadDirection.LocalY, 1, 3, 0.5, 2.5));
        g.Add(new MemberPointLoad(m.GetMember(3), LoadDirection.GlobalZ, -20, 2));
        var q = m.AddLoadCase(new LoadCase("Q; uso") { Nature = LoadNature.Variable });
        q.Add(new NodalLoad(m.GetNode(3), Fx: 8, Fz: -5, My: 1.5));
        q.Add(new MemberTemperatureLoad(m.GetMember(3), 15, GradientZ: 4));
        q.Add(new SupportDisplacement(m.GetNode(2), Uz: -0.01));
        return m;
    }

    [Fact]
    public void Ida_e_volta_da_o_mesmo_texto_e_os_mesmos_deslocamentos()
    {
        var original = Frame();
        var csv = ModelCsv.Write(original);

        var read = ModelCsv.Read(csv);

        Assert.True(read.Succeeded, string.Join("; ", read.Errors.Select(e => $"{e.Line}: {e.Message}")));
        Assert.Equal(csv, ModelCsv.Write(read.Model!));
        Assert.Equal(MemberBehavior.Truss, read.Model!.GetMember(4).Behavior);
        Assert.Equal(90, read.Model.GetMember(2).RollAngle);
        foreach (var name in new[] { "G", "Q; uso" })
        {
            var a = LinearStaticAnalysis.Run(original, original.LoadCases.Single(c => c.Name == name));
            var b = LinearStaticAnalysis.Run(read.Model, read.Model.LoadCases.Single(c => c.Name == name));
            foreach (var n in original.Nodes)
            {
                var (u, v) = (a.Displacement(n.Id), b.Displacement(n.Id));
                Assert.Equal([u.Ux, u.Uy, u.Uz, u.Rx, u.Ry, u.Rz], [v.Ux, v.Uy, v.Uz, v.Rx, v.Ry, v.Rz]);
            }
        }
    }

    /// <summary>Modificadores de rigidez (Beachlife: 0,8 na flexão em 178 barras) e trechos rígidos mudam o cálculo: vão e voltam.</summary>
    [Fact]
    public void Modificadores_e_trechos_rigidos_voltam()
    {
        var back = ModelCsv.Read(ModelCsv.Write(Frame())).Model!.GetMember(3);
        Assert.Equal(StiffnessModifiers.Bending(0.8), back.Modifiers);
        Assert.Equal((new Vector3(0.1, 0, 0), new Vector3(-0.1, 0, 0)), (back.OffsetAtStart, back.OffsetAtEnd));
        Assert.Null(ModelCsv.Read(ModelCsv.Write(Frame())).Model!.GetMember(1).Modifiers);

        var bad = ModelCsv.Write(Frame()).Replace("1/0,8/0,8/1/1/1", "1/0/0,8/1/1/1", StringComparison.Ordinal);
        Assert.Contains(ModelCsv.Read(bad).Errors, e => e.Message.Contains("positivo", StringComparison.Ordinal));
    }

    [Fact]
    public void Secao_e_material_podem_vir_de_fora_pelo_nome()
    {
        var catalog = new Section("W 250 x 32,7", 1, 1, 1, 1) { Profile = new CatalogReference("Gerdau", "W 250 x 32,7") };

        var read = ModelCsv.Read(ModelCsv.Write(Frame()), name => name == catalog.Name ? catalog : null);

        Assert.Same(catalog, read.Model!.GetMember(3).Section);
        Assert.Equal(3.4e-3, read.Model.GetMember(1).Section.Area);
    }

    [Fact]
    public void Erro_em_qualquer_linha_nao_da_modelo_e_diz_a_linha()
    {
        var csv = ModelCsv.Write(Frame());
        var lines = csv.Split('\n').ToList();
        var member = lines.FindIndex(l => l.StartsWith("3;3;4;", StringComparison.Ordinal));
        lines[member] = "3;3;9;W 250 x 32,7;\"aço; A572\";portico;0";
        var load = lines.FindIndex(l => l.StartsWith("G;permanente;pontual", StringComparison.Ordinal));
        lines[load] = lines[load].Replace("pontual", "pontiaguda");

        var read = ModelCsv.Read(string.Join('\n', lines));

        Assert.Null(read.Model);
        var error = Assert.Single(read.Errors);
        Assert.Equal(member + 1, error.Line);
        Assert.Contains("nó 9", error.Message);
        Assert.False(ModelCsv.Read("no;x;y;z\n1;0;0;0").Succeeded);
    }
}
