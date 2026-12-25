using System.Security.Cryptography;
using Reacao.Core.Model;
using Reacao.Interop.Ifc;
using Reacao.Solver;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>
/// Leitura de um IFC feito fora do Reação (roteiro 6.1c): o exemplo "structural-curve-member" da buildingSMART
/// (IFC4X3_ADD2, unidades em polegada e libra-força), descrito no anexo E da IFC 4.3. O repositório de amostras não
/// declara licença, então o arquivo não entra no nosso: o teste o baixa de um commit fixo e confere o SHA-256. Sem
/// rede, o teste é pulado.
/// </summary>
public class IfcExternalFileTests
{
    private const string Url =
        "https://raw.githubusercontent.com/buildingSMART/IFC4.3.x-sample-models/56660530270b5b4b778362719ba6db5ecc9846c1/models/structural-analysis-model/structural-curve-member/structural-curve-member.ifc";

    private const string Sha256 = "9ccd7cc699cddf11979bbba51ba8c239f32077b64e61aabd6edc7de36636e32a";

    private const double Inch = 0.0254;
    private const double PoundForce = 4.44822162e-3;

    private static async Task<string> Download()
    {
        var cache = Path.Combine(Path.GetTempPath(), "reacao-ifc", Sha256 + ".ifc");
        if (!File.Exists(cache))
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                var bytes = await http.GetByteArrayAsync(Url, TestContext.Current.CancellationToken);
                Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                await File.WriteAllBytesAsync(cache, bytes, TestContext.Current.CancellationToken);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                Assert.Skip($"Sem acesso ao arquivo de exemplo da buildingSMART: {e.Message}");
            }
        }

        var data = await File.ReadAllBytesAsync(cache, TestContext.Current.CancellationToken);
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(data)));
        return System.Text.Encoding.UTF8.GetString(data);
    }

    [Fact]
    public async Task Portico_da_buildingSMART_em_polegadas()
    {
        var import = IfcImporter.Import(await Download());

        // O arquivo traz J como "TorsionalSectionModulus", nome que o Pset_ProfileMechanical não tem: J sai da forma do I.
        var warning = Assert.Single(import.Warnings);
        Assert.Contains("J calculado(s) pela forma", warning);
        var model = import.Model;
        Assert.Equal(ModelSpace.Space, model.Space);

        // Nós: pilares de 120 in, vão de 192 in, no plano XZ.
        var expected = new[] { (0.0, 0.0), (0.0, 120.0), (192.0, 0.0), (192.0, 120.0) };
        Assert.Equal(expected.Length, model.Nodes.Count);
        foreach (var (x, z) in expected)
        {
            Assert.Single(model.Nodes, n => Math.Abs(n.X - x * Inch) < 1e-9 && n.Y == 0 && Math.Abs(n.Z - z * Inch) < 1e-9);
        }

        // Apoios: engaste nos dois pés.
        Assert.Equal(2, model.Supports.Count);
        Assert.All(model.Supports, s =>
        {
            Assert.Equal(0, s.Node.Z);
            Assert.All(s.Fixes, Assert.True);
        });

        // Barras: W10X30 de aço A36. Área e inércias em in² e in⁴ no arquivo; massa específica em lb/in³.
        Assert.Equal(3, model.Members.Count);
        Assert.All(model.Members, m =>
        {
            Assert.Equal(MemberBehavior.Frame, m.Behavior);
            Assert.Equal("W10X30", m.Section.Name);
            Assert.Equal(8.84 * Math.Pow(Inch, 2), m.Section.Area, 1e-12);
            Assert.Equal(170 * Math.Pow(Inch, 4), m.Section.InertiaY, 1e-14);
            Assert.Equal(16.7 * Math.Pow(Inch, 4), m.Section.InertiaZ, 1e-14);
            Assert.Equal("ASTM A36", m.Material.Name);
            // A unidade declarada é lb/in³ com a polegada cúbica arredondada no arquivo (1,639E-05 m³): vale a declarada.
            Assert.Equal(0.284011391108717 * 0.45359237 / 1.639e-5 / 1000, m.Material.MassDensity, 1e-9);
        });

        // Axis do arquivo é o z local: X global nos pilares, Z global na viga. A inércia maior (Y) fica no plano do pórtico.
        var beam = model.Members.Single(m => m.Start.Z > 0 && m.End.Z > 0);
        foreach (var m in model.Members)
        {
            var axes = m.LocalAxes();
            var z = m == beam ? (0.0, 0.0, 1.0) : (1.0, 0.0, 0.0);
            Assert.Equal(z.Item1, axes[2, 0], 1e-12);
            Assert.Equal(z.Item2, axes[2, 1], 1e-12);
            Assert.Equal(z.Item3, axes[2, 2], 1e-12);
        }

        // Carga: -100 lbf/in vertical na metade direita da viga (de 96 in a 192 in).
        var load = Assert.Single(model.LoadCases);
        var q = Assert.Single(load.DistributedLoads);
        Assert.Same(beam, q.Member);
        Assert.Equal(LoadDirection.GlobalZ, q.Direction);
        Assert.Equal(-100 * PoundForce / Inch, q.StartValue, 1e-9);
        Assert.Equal(-100 * PoundForce / Inch, q.EndValue, 1e-9);
        Assert.Equal(96 * Inch, q.StartPosition, 1e-12);
        Assert.Equal(192 * Inch, q.EndPosition!.Value, 1e-12);
        Assert.Empty(load.UniformLoads);
        Assert.Empty(load.NodalLoads);
        Assert.Empty(load.PointLoads);

        // Reações contra as do próprio arquivo (IfcStructuralPointReaction, 1ª ordem). As verticais vêm quase só da
        // estática e batem em 0,1%. Empuxo e momento dependem de deformações que o arquivo não descreve (área de
        // cisalhamento ausente, E de 29 psi), e o programa que o gerou dá de 2% a 6% abaixo de Euler-Bernoulli: a
        // conferência ali é de sinal e ordem de grandeza.
        var (solvable, solvableLoad) = WithTorsion(model);
        var result = LinearStaticAnalysis.Run(solvable, solvableLoad);
        var left = result.Reaction(model.Supports.Single(s => s.Node.X == 0).Node.Id);
        var right = result.Reaction(model.Supports.Single(s => s.Node.X > 0).Node.Id);
        Assert.Equal(9600 * PoundForce, left.Fz + right.Fz, 1e-9);
        Assert.Equal(2278.52897011915 * PoundForce, left.Fz, 2278.5 * PoundForce * 1e-3);
        Assert.Equal(7321.47102988085 * PoundForce, right.Fz, 7321.5 * PoundForce * 1e-3);
        Assert.Equal(1422.66326629449 * PoundForce, left.Fx, 1422.7 * PoundForce * 0.1);
        Assert.Equal(-1422.73493120008 * PoundForce, right.Fx, 1422.7 * PoundForce * 0.1);
        Assert.Equal(66694.8548930371 * PoundForce * Inch, left.My, 66695 * PoundForce * Inch * 0.1);
        Assert.Equal(-43375.4476654014 * PoundForce * Inch, right.My, 43375 * PoundForce * Inch * 0.1);
    }

    /// <summary>
    /// O motor pede J nas barras de pórtico. Usa a J tabelada do W10X30 (0,622 in⁴, AISC Steel Construction Manual,
    /// 15ª ed., tabela 1-1), a mesma que o arquivo traz com outro nome; a torção não entra neste pórtico plano.
    /// </summary>
    private static (StructuralModel Model, LoadCase Load) WithTorsion(StructuralModel model)
    {
        var copy = new StructuralModel(model.Space);
        foreach (var n in model.Nodes)
        {
            copy.AddNode(n.Id, n.X, n.Y, n.Z);
        }

        Node Node(Node n) => copy.Nodes.Single(x => x.Id == n.Id);
        foreach (var s in model.Supports)
        {
            copy.AddSupport(new Support(Node(s.Node), s.Fixes, s.Springs));
        }

        foreach (var m in model.Members)
        {
            var section = m.Section with { TorsionConstant = 0.622 * Math.Pow(Inch, 4) };
            copy.AddMember(new Member(m.Id, Node(m.Start), Node(m.End), section, m.Material) { RollAngle = m.RollAngle });
        }

        var load = new LoadCase(model.LoadCases[0].Name);
        foreach (var q in model.LoadCases[0].DistributedLoads)
        {
            load.Add(q with { Member = copy.Members.Single(x => x.Id == q.Member.Id) });
        }

        copy.AddLoadCase(load);
        return (copy, load);
    }
}
