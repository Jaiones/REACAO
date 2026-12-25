using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Materiais oferecidos às barras: aços (inclusive os ZAR dos formados a frio), concretos e madeiras da NBR 7190-1:2022,
/// o material que acompanha o perfil escolhido e a ida e volta pelo arquivo.
/// </summary>
public sealed class MaterialChoicesTests
{
    private static IReadOnlyList<Material> Choices() => MaterialChoices.For(ModelBridge.FromModel(SampleModels.Frame()));

    [Fact]
    public void Lista_traz_aco_zincado_concreto_e_madeira_com_o_tipo()
    {
        var list = Choices();
        Assert.Equal(list.Count, list.Select(m => m.Name).Distinct().Count());
        Assert.Equal(MaterialKind.Steel, list.Single(m => m.Name == "ZAR 345").Kind);
        Assert.Equal(MaterialKind.CastInPlaceConcrete, list.Single(m => m.Name == "C30").Kind);
        var d30 = list.Single(m => m.Name == "D30");
        Assert.Equal(MaterialKind.Timber, d30.Kind);
        Assert.Equal(12_000e3 / 16, d30.ShearModulus, 6); // NBR 7190-1:2022, 5.8.7
        Assert.Equal(700e3, list.Single(m => m.Name == "C24").ShearModulus, 6); // Tabela 3, G_m
    }

    [Fact]
    public void Perfil_de_madeira_ou_de_concreto_troca_o_aco_e_o_de_aco_troca_a_madeira()
    {
        var list = Choices();
        var steel = list.First(m => m.Kind == MaterialKind.Steel);
        var timber = ConcreteSections.TryParse("Mad 6x16", out var t) ? t!.ToCoreSection() : throw new InvalidOperationException();
        var concrete = ConcreteSections.TryParse("Ret 20x50", out var c) ? c!.ToCoreSection() : throw new InvalidOperationException();
        var ue = ProfileCatalogs.Isoeste.Families.First(f => f.Shape == ProfileShape.ColdFormedLippedChannel).Profiles[0].ToCoreSection();

        Assert.Equal(MaterialKind.Timber, MaterialChoices.Matching(timber, list, steel)!.Kind);
        Assert.Equal(MaterialKind.CastInPlaceConcrete, MaterialChoices.Matching(concrete, list, steel)!.Kind);
        Assert.Equal(MaterialKind.Steel, MaterialChoices.Matching(ue, list, list.Single(m => m.Name == "D30"))!.Kind);
        Assert.Null(MaterialChoices.Matching(ue, list, steel)); // o aço escolhido fica
        Assert.Null(MaterialChoices.Matching(new Section("digitada", 0.01, 1e-5, 1e-5, 1e-6), list, steel));
        var al = ProfileCatalogs.Aluminum.Profiles[0].ToCoreSection();
        Assert.Equal("6061-T6", MaterialChoices.Matching(al, list, steel)!.Name); // perfil de alumínio troca o aço pela 1ª liga
        Assert.Equal(MaterialKind.Steel, MaterialChoices.Matching(ue, list, list.Single(m => m.Name == "6063-T5"))!.Kind);
    }

    [Fact]
    public void Madeira_e_ZAR_sobrevivem_a_salvar_e_abrir()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 4, 0, 0);
        var n3 = model.AddNode(3, 8, 0, 0);
        var d30 = TimberClasses.D30.ToCoreMaterial(TimberClasses.D30.ShearModulus);
        var zar = SteelGrades.ZAR345.ToCoreMaterial();
        model.AddMember(new Member(1, a, b, ConcreteSections.TryParse("Mad 6x16", out var t) ? t!.ToCoreSection() : null!, d30));
        model.AddMember(new Member(2, b, n3, ProfileCatalogs.Isoeste.Families.First(f => f.Shape == ProfileShape.ColdFormedLippedChannel).Profiles[0].ToCoreSection(), zar));

        var back = ModelFile.FromJson(ModelFile.ToJson(model));
        Assert.Equal(d30, back.Members.First(m => m.Id == 1).Material);
        Assert.Equal(zar, back.Members.First(m => m.Id == 2).Material);
        Assert.NotNull(SteelGrades.Find(back.Members.First(m => m.Id == 2).Material.Name));
        Assert.NotNull(TimberClasses.Find(back.Members.First(m => m.Id == 1).Material.Name));
    }
}
