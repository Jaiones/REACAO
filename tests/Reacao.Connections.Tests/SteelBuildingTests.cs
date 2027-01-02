using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Prédio de aço de três andares, 2 × 2 vãos: o gerador no nó intermediário e no topo dos pilares.</summary>
public sealed class SteelBuildingTests
{
    internal static StructuralModel Building(bool rigidY = false)
    {
        // 2 × 2 vãos de 6 m, 3 andares de 3,5 m; pilares CS 300 × 62 por andar; vigas VS 450 × 51 contínuas em X (pórtico)
        // e articuladas em Y.
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var (col, beam) = (P("CS 300 x 62"), P("VS 450 x 51"));
        var pinned = new EndConnection(My: 0, Mz: 0);
        int nid = 1, mid = 1;
        var nodes = new Dictionary<(int, int, int), Node>();
        for (var k = 0; k <= 3; k++)
            for (var j = 0; j <= 2; j++)
                for (var i = 0; i <= 2; i++)
                    nodes[(i, j, k)] = model.AddNode(nid++, 6 * i, 6 * j, 3.5 * k);
        for (var k = 0; k < 3; k++)
            for (var j = 0; j <= 2; j++)
                for (var i = 0; i <= 2; i++)
                    model.AddMember(new Member(mid++, nodes[(i, j, k)], nodes[(i, j, k + 1)], col, steel));
        for (var k = 1; k <= 3; k++)
        {
            for (var j = 0; j <= 2; j++)
                for (var i = 0; i < 2; i++)
                    model.AddMember(new Member(mid++, nodes[(i, j, k)], nodes[(i + 1, j, k)], beam, steel));
            for (var i = 0; i <= 2; i++)
                for (var j = 0; j < 2; j++)
                    model.AddMember(new Member(mid++, nodes[(i, j, k)], nodes[(i, j + 1, k)], beam, steel) { ConnectionAtStart = rigidY ? EndConnection.Rigid : pinned, ConnectionAtEnd = rigidY ? EndConnection.Rigid : pinned });
        }

        return model;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Predio_de_aco_tem_ligacao_em_toda_ponta_de_viga_e_nenhuma_peca_cruzada(bool rigidY)
    {
        // Pedido do coordenador (22/12): no topo dos pilares a viga da alma ficava sem ligação (12 de 36 pontas) e, com as
        // vigas da alma contínuas, a chapa rente dela cruzava os enrijecedores das chapas estendidas da mesa (10 mm).
        var model = Building(rigidY);
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference());
        model.Connections = made.Connections;
        Assert.Equal(72, made.Connections.Count);
        Assert.Equal(36, made.Connections.Count(c => c is GenericConnection { Template: nameof(ClassicTemplates.ExtendedEndPlate) }));
        // A viga da alma: chapa de cisalhamento na articulada e chapas de continuidade na contínua.
        Assert.Equal(36, made.Connections.Count(c => rigidY ? c is GenericConnection { Template: nameof(ClassicTemplates.WebContinuity) } : c is ShearPlateConnection { Face: SupportFace.ColumnWeb }));
        Assert.Empty(ConnectionInterference.Find(model));
        Assert.DoesNotContain(ConnectionGenerator.Mismatches(model, made.Connections), m => m.Kind == ConnectionMismatchKind.PinnedOnContinuousEnd);
    }
}
