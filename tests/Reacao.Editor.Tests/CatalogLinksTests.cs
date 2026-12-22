using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Ao abrir, as seções de aço sem referência ao catálogo (arquivos antigos, importados) são ligadas a ele pelo nome e
/// pelas propriedades; sem a referência, nenhuma ligação era gerada.
/// </summary>
public sealed class CatalogLinksTests
{
    // Pórtico de 6 m x 4 m: pilares W 250 x 73,0 e viga W 360 x 32,9 gravados sem a referência; uma seção sem par.
    private static string OldFile()
    {
        static Section Bare(string designation) =>
            ProfileCatalogs.Gerdau.TryFind(designation, out var p) ? p.ToCoreSection() with { Profile = null, AxisOnLocalY = null } : throw new InvalidOperationException();
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 4);
        m.AddNode(3, 6, 0, 4);
        m.AddNode(4, 6, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), Bare("W 250 x 73,0"), steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), Bare("W 360 x 32,9"), steel));
        m.AddMember(new Member(3, m.GetNode(4), m.GetNode(3), Bare("W 250 x 73,0"), steel));
        m.AddMember(new Member(4, m.GetNode(1), m.GetNode(3), Bare("W 360 x 32,9") with { Name = "Diagonal especial" }, steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(4), [true, true, true, true, true, true]));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public void Secoes_antigas_ganham_a_referencia_e_geram_ligacoes()
    {
        var s = new DocumentSession();
        s.OpenJson(OldFile());

        Assert.Equal(["W 250 x 73,0", "W 360 x 32,9"], s.LastCatalogLinks.Linked);
        Assert.Equal(["Diagonal especial"], s.LastCatalogLinks.Unmatched);
        Assert.Equal("W 360 x 32,9", s.Document.Members[2].Section.Profile!.Designation);
        Assert.Null(s.Document.Members[4].Section.Profile);
        Assert.False(s.IsDirty);
        Assert.NotEmpty(ConnectionGenerator.Generate(s.BuildModel()).Connections);
    }
}
