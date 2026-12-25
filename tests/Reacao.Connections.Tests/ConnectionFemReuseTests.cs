using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Várias combinações na mesma malha dão o mesmo que uma análise para cada, com o contato de cada uma.</summary>
public class ConnectionFemReuseTests
{
    [Theory]
    [InlineData(false)] // chapa de extremidade no pilar: contato entre as chapas
    [InlineData(true)] // base de pilar: apoio no concreto, só compressão
    public void Combinacoes_na_mesma_malha_conferem_com_a_analise_de_cada_uma(bool columnBase)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string name) => new(name, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, name) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        SteelConnection c = columnBase ? ConnectionDefaults.ColumnBase(model, 1, 3, 1) : ConnectionDefaults.EndPlate(model, 1, 1, 1, 2);
        var g = ConnectionTemplates.ToGeneric(model, c);
        MemberLoad At(double fz, double my) => new(g.SupportedMember, new Vector3(0, 0, fz), new Vector3(0, my, 0));
        // Momento nos dois sentidos: o contato que abre numa combinação trabalha na outra e tem de voltar.
        IReadOnlyList<MemberLoad>[] sets = [[At(-50, 30)], [At(-50, -30)], [At(-50, 30)]];

        var k = 0;
        var active = new List<int>();
        foreach (var shared in ConnectionFem.AnalyzeEach(model, g, sets, 0.05))
        {
            var alone = ConnectionFem.Analyze(model, g, sets[k++], 0.05);
            Assert.Equal(alone.Mesh.Members.Select(m => m.Id).Order(), shared.Mesh.Members.Select(m => m.Id).Order());
            Assert.All(alone.Parts.Zip(shared.Parts), p => Assert.Equal(p.First.MaxVonMises, p.Second.MaxVonMises, p.First.MaxVonMises * 1e-6));
            Assert.Equal(alone.ConcretePressure, shared.ConcretePressure, alone.ConcretePressure * 1e-6);
            active.Add(shared.Mesh.Members.Aggregate(0, (h, m) => h ^ m.Id.GetHashCode() * 397));
        }

        Assert.Equal(3, k);
        Assert.NotEqual(active[0], active[1]); // o contato muda de uma combinação para a outra
        Assert.Equal(active[0], active[2]);
    }
}
