using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Verificação pelos elementos finitos (8.8a, ADR 0163): parafusos e soldas pelas forças da malha.</summary>
public class ConnectionFemChecksTests
{
    // Pilar CS 300 × 62 contínuo (nós 3, 1, 4 em z = 0, 3, 6); viga VS 450 × 51 do nó 1 ao nó 2, ao longo de +X.
    private static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        model.AddMember(new Member(4, n1, model.AddNode(4, 0, 0, 6), Profile("CS 300 x 62"), steel));
        return model;
    }

    [Fact]
    public void Cortante_no_centro_do_grupo_divide_igual_entre_os_parafusos_e_passa_pela_solda()
    {
        // Chapa de cisalhamento padrão (3 parafusos A325 de 16 mm numa coluna, filete de 6 mm, 0,21 m) com 100 kN para
        // baixo e o momento que zera a flexão na linha dos parafusos: cada parafuso leva V/3 (grupo concêntrico) e a solda
        // leva os 100 kN.
        const double v = 100;
        var model = Model();
        var sp = ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2);
        var g = ConnectionTemplates.ToGeneric(model, sp);
        var probe = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(2, new Vector3(0, 0, -v), Vector3.Zero) }, meshSize: 0.04);
        var xb = probe.BoltLinks.Select(l => probe.Mesh.Members.First(m => m.Id == l.Member)).Average(m => (m.Start.X + m.End.X) / 2);
        var fem = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(2, new Vector3(0, 0, -v), new Vector3(0, v * xb, 0)) }, meshSize: 0.04);

        var shears = fem.BoltLinks.Select(l => fem.Result.MemberEnd(l.Member)).Select(f => Math.Sqrt(f.FyJ * f.FyJ + f.FzJ * f.FzJ)).ToList();
        Assert.Equal(3, shears.Count);
        // 8%: com malha de 40 mm e passo de 70 mm, o anel de nós dos parafusos das pontas pega um nó a mais que o do meio.
        Assert.All(shears, s => Assert.Equal(v / 3, s, v / 3 * 0.08));
        Assert.Equal(v, shears.Sum(), v * 0.03);

        // F_v,Rd de um plano de corte com a rosca nele (NBR 8800, 6.3.3.2).
        var checks = ConnectionFem.Check(model, g, fem);
        var rd = Nbr8800Connections.BoltShear(0.016, BoltMaterial.A325, threadsInPlane: true).Resistance;
        var bolt = checks.Where(c => c.Part == 3 && c.Title.EndsWith("cortante")).ToList();
        Assert.Equal(3, bolt.Count);
        Assert.All(bolt, c => Assert.Equal(v / 3 / rd, c.Utilization, v / 3 / rd * 0.08));
        Assert.Contains(checks, c => c.Part == 2 && c.Title.Contains("pressão de contato"));
        Assert.Contains(checks, c => c.Part == -2 && c.Title.Contains("pressão de contato"));
        Assert.Equal(new[] { -4, -2, -1, 2 }, checks.Where(c => c.Title.StartsWith("Tensão")).Select(c => c.Part).Order());

        // A solda leva toda a cortante; o pior elo passa da média V/ℓ num filete (F_w,Rd por metro = 0,6·0,7·d_w·f_w/γ_w2).
        var welds = fem.WeldLinks.Select(w => (w, f: fem.Result.MemberEnd(w.Member), m: fem.Mesh.Members.First(x => x.Id == w.Member))).ToList();
        var vertical = welds.Sum(x => { var r = x.m.LocalAxes(); return r[0, 2] * x.f.FxJ + r[1, 2] * x.f.FyJ + r[2, 2] * x.f.FzJ; });
        Assert.Equal(v, Math.Abs(vertical), v * 0.02);
        var average = v / sp.Weld.Length / (0.6 * 0.7 * sp.Weld.Leg * sp.Weld.ElectrodeStrength / 1.35);
        Assert.InRange(checks.Single(c => c.Part == 4).Utilization, 0.9 * average, 2 * average);
    }
}
