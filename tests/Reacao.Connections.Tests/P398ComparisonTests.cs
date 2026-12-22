using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Comparação com o SCI P398 (Joints in Steel Construction: Moment-Resisting Joints to Eurocode 3, 2013). As diferenças,
/// com a causa, estão em docs/benchmarks.md ("Ligações de momento: SCI P398").
/// </summary>
public sealed class P398ComparisonTests
{
    [Fact]
    public void Chapa_de_extremidade_estendida_do_exemplo_C1_no_momento_resistente_do_P398_nao_passa_no_Reacao()
    {
        // SCI P398, exemplo C.1 (ligação aparafusada com chapa de extremidade, pilar sem enrijecedor, folha 22 de 23):
        // viga 533 × 210 × 92 UKB em pilar 254 × 254 × 107 UKC, chapa 670 × 250 × 25, M24 8.8, gabarito 100, linhas a
        // 40 mm acima da mesa tracionada e a 100 e 190 mm abaixo dela. M_j,Rd = 416 kN·m. Aqui com os perfis W mais
        // próximos (W 530 × 92,0 e W 250 × 101,0) e a malha de elementos finitos: nesse momento a 1ª linha passa de
        // F_t,Rd (o P398 dá 377 kN à linha 1, limitada pelo T-stub; a malha leva 2 × 242 kN). Do lado da segurança.
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.0117, 5.5e-4, 2.8e-5, 7e-7) { Profile = new CatalogReference(ProfileCatalogs.Gerdau.Name, d) };
        var node = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), node, Profile("W 250 x 101,0"), steel));
        model.AddMember(new Member(2, node, model.AddNode(2, 6, 0, 3), Profile("W 530 x 92,0"), steel));
        model.AddMember(new Member(4, node, model.AddNode(4, 0, 0, 6), Profile("W 250 x 101,0"), steel));
        var beam = model.Members.First(m => m.Id == 2);
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)!.Value;
        var (h, tf, at) = (D(beam, "d"), D(beam, "tf"), D(model.Members.First(m => m.Id == 1), "d") / 2);
        const double tp = 0.025, top = 0.090;
        var layout = new BoltGroup(0.024, "ISO 4016 classe 8.8", 1, 2, 0.090, 0.100, 0.075, 0.050, ThreadsInShearPlane: true);
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, 2, at + tp),
            PlateOperation.Rectangle(2, 0.250, 0.670, tp, "MR250", new PartPlacement(2, at, 0, (h / 2 + top - (0.670 - h / 2 - top)) / 2, PartPlane.YZ)),
        };
        var rows = new[] { h / 2 + 0.040, h / 2 - 0.060, h / 2 - 0.150, -h / 2 + tf + 0.045 };
        ops.AddRange(rows.Select((z, i) => new BoltOperation(3 + i, layout, new PartPlacement(2, at, 0, z, PartPlane.YZ), new[] { 2, -1 })));
        ops.Add(new WeldOperation(7, 2, 2, true, new FilletWeld(0.012, 2 * 0.2093, 485e3)));
        ops.Add(new WeldOperation(8, 2, 2, true, new FilletWeld(0.008, 2 * (h - 2 * tf), 485e3)));
        var g = new GenericConnection(1, 1, 1, 2, SupportFace.ColumnFlange, ops);

        var loads = new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, 416, 0)) };
        var checks = ConnectionFem.Check(model, g, ConnectionFem.Analyze(model, g, loads, meshSize: 0.04));

        var first = checks.Where(c => c.Part == 3 && c.Title.EndsWith(": tração")).Max(c => c.Utilization);
        var second = checks.Where(c => c.Part == 4 && c.Title.EndsWith(": tração")).Max(c => c.Utilization);
        Assert.InRange(first, 1.0, 1.4);
        Assert.True(second < first);
    }
}
