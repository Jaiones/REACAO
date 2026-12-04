using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;
using Reacao.Solver;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

/// <summary>Ponte do catálogo para o modelo do núcleo e uso no solver. Unidades: kN e m.</summary>
public class CoreAdapterTests
{
    [Fact]
    public void Perfil_de_catalogo_vira_secao_do_nucleo()
    {
        var profile = ProfileCatalogs.Gerdau.Find("W 310 x 38,7");

        var strong = profile.ToCoreSection();
        var weak = profile.ToCoreSection(BendingAxis.Y);

        // Área e inércias calculadas pelas cotas; os números são os da tabela da Gerdau, para conferir.
        Assert.Equal("W 310 x 38,7", strong.Name);
        Near(49.7e-4, strong.Area, relative: 3e-3);
        Near(8581e-8, strong.InertiaY, relative: 1e-3);
        Near(727e-8, strong.InertiaZ, relative: 6e-3);
        Near(profile.Properties.Ix, strong.InertiaY);
        Near(profile.Properties.Iy, strong.InertiaZ);
        Near(profile.Properties.J, strong.TorsionConstant);
        Near(profile.Properties.Cw ?? 0.0, strong.WarpingConstant);

        // Perfil deitado: as inércias trocam de eixo.
        Near(profile.Properties.Iy, weak.InertiaY);
        Near(profile.Properties.Ix, weak.InertiaZ);
    }

    [Fact]
    public void Retangulo_envolvente_nos_eixos_locais_para_os_pontos_de_insercao()
    {
        // ADR 0050: Section.Bounds a partir do centroide. W 310 x 32,7 (Gerdau): d = 313 mm, bf = 102 mm, simétrico.
        var w = ProfileCatalogs.Gerdau.Find("W 310 x 32,7");
        var standing = w.ToCoreSection().Bounds!;
        Near(-0.051, standing.YMin);
        Near(0.051, standing.YMax);
        Near(-0.1565, standing.ZMin);
        Near(0.1565, standing.ZMax);
        var (topY, topZ) = standing.PointOf(InsertionPoint.TopCenter);
        Near(0.0, topY);
        Near(0.1565, topZ);

        // Deitado: a altura passa para o y local e a largura para o z local.
        var lying = w.ToCoreSection(BendingAxis.Y).Bounds!;
        Near(-0.1565, lying.YMin);
        Near(0.1565, lying.YMax);
        Near(-0.051, lying.ZMin);
        Near(0.051, lying.ZMax);

        // Seção assimétrica: viga L de concreto, bw = 20, h = 50, mesa 60 × 12 cm para a direita da alma.
        // Centroide (Gere, cap. 12, seção 12.3): xc = Σ A·x / A, yc = Σ A·y / A pelos dois retângulos.
        double af = 0.60 * 0.12, aw = 0.20 * 0.38, a = af + aw;
        double xc = (af * 0.30 + aw * 0.10) / a, yc = (af * 0.44 + aw * 0.19) / a;
        var l = ProfileCatalogs.FindAll("L 20x50 mesa 60x12").Single();
        var b = l.ToCoreSection().Bounds!;
        Near(-xc, b.YMin);
        Near(0.60 - xc, b.YMax);
        Near(-yc, b.ZMin);
        Near(0.50 - yc, b.ZMax);
        var turned = l.ToCoreSection(BendingAxis.Y).Bounds!;
        Near(-(0.50 - yc), turned.YMin);
        Near(yc, turned.YMax);
        Near(-xc, turned.ZMin);
        Near(0.60 - xc, turned.ZMax);
    }

    [Fact]
    public void Material_do_catalogo_leva_o_tipo_para_a_norma()
    {
        // ADR 0049, decisão 1: o tipo do material escolhe a linha do γg do peso próprio
        // (NBR 8681:2025, Tabela 1) e não muda rigidez, peso nem massa.
        Assert.All(SteelGrades.All, g => Assert.Equal(MaterialKind.Steel, g.ToCoreMaterial().Kind));
        var cast = Concrete.FromFck(30).ToCoreMaterial();
        var precast = Concrete.FromFck(30).ToCoreMaterial(precast: true);
        Assert.Equal(MaterialKind.CastInPlaceConcrete, cast.Kind);
        Assert.Equal(MaterialKind.PrecastConcrete, precast.Kind);
        Assert.Equal(MaterialKind.CastInPlaceConcrete, Concrete.FromFck(70).ToCoreMaterial().Kind);
        Assert.Equal(cast with { Kind = MaterialKind.PrecastConcrete }, precast);
    }

    [Fact]
    public void Secao_parametrica_e_materiais_viram_tipos_do_nucleo()
    {
        var section = new RectangleSection(0.2, 0.5, "V 20x50").ToCoreSection();
        var concrete = Concrete.FromFck(30).ToCoreMaterial();
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();

        Assert.Equal("V 20x50", section.Name);
        Near(0.1, section.Area);
        Near(0.2 * 0.125 / 12, section.InertiaY);
        Near(0.5 * 0.008 / 12, section.InertiaZ);
        Assert.Equal("C30", concrete.Name);
        Near(0.875 * 5600 * Math.Sqrt(30) * 1000, concrete.ElasticModulus); // Ecs
        Near(25, concrete.UnitWeight);
        Near(concrete.ElasticModulus / 2.4, concrete.ShearModulus);
        Near(25 / 9.80665, concrete.MassDensity);
        Near(200e6, steel.ElasticModulus);
        Near(7850 * 9.80665 / 1000, steel.UnitWeight);
        Near(77e6, steel.ShearModulus);
        Near(1.2e-5, steel.ThermalExpansion);
        Near(7.85, steel.MassDensity);
    }

    /// <summary>
    /// ADR 0046 (issue #25, parte 2): a seção do núcleo guarda o eixo do perfil que ficou no y local e a referência
    /// ao catálogo, e isso sobrevive à gravação no arquivo .reacao.
    /// </summary>
    [Fact]
    public void Secao_guarda_orientacao_e_referencia_do_catalogo()
    {
        var profile = ProfileCatalogs.Gerdau.Find("W 310 x 38,7");
        var standing = profile.ToCoreSection();
        var lying = profile.ToCoreSection(BendingAxis.Y);
        Assert.Equal(SectionAxis.X, standing.AxisOnLocalY);
        Assert.Equal(SectionAxis.Y, lying.AxisOnLocalY);
        Assert.Equal(new CatalogReference(ProfileCatalogs.Gerdau.Name, "W 310 x 38,7"), standing.Profile);
        Assert.Equal(standing.Profile, lying.Profile);
        Assert.NotEqual(standing, lying);

        // Seção paramétrica, fora dos catálogos: orientação sim, referência não.
        var parametric = new ISection(0.3, 0.15, 0.006, 0.01, name: "I soldado").ToCoreSection(BendingAxis.Y);
        Assert.Equal(SectionAxis.Y, parametric.AxisOnLocalY);
        Assert.Null(parametric.Profile);

        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 0);
        model.AddMember(new Member(1, a, b, lying, SteelGrades.A572Grade50.ToCoreMaterial()));
        var back = Reacao.Core.IO.ModelFile.FromJson(Reacao.Core.IO.ModelFile.ToJson(model)).GetMember(1).Section;
        Assert.Equal(lying, back);
        Assert.Equal(SectionAxis.Y, back.AxisOnLocalY);
        Assert.Equal("W 310 x 38,7", back.Profile!.Designation);
    }

    [Fact]
    public void Viga_biapoiada_de_perfil_W_no_solver_3D()
    {
        // Gere, cap. 9: flecha no meio do vão 5wL⁴/(384EI). Carga vertical (−Z) flete em torno do y local
        // e usa Ix do perfil em pé; carga lateral (Y) flete em torno do z local e usa Iy do perfil.
        const double w = 10, l = 6;
        var profile = ProfileCatalogs.Gerdau.Find("W 310 x 38,7");
        var section = profile.ToCoreSection();
        var material = SteelGrades.A572Grade50.ToCoreMaterial();
        var eiStrong = 200e6 * profile.Properties.Ix;
        var eiWeak = 200e6 * profile.Properties.Iy;

        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var mid = model.AddNode(2, l / 2, 0, 0);
        var b = model.AddNode(3, l, 0, 0);
        var m1 = model.AddMember(new Member(1, a, mid, section, material));
        var m2 = model.AddMember(new Member(2, mid, b, section, material));
        // Rótula com torção impedida num lado; no outro, só Y, Z e torção impedidos.
        model.AddSupport(new Support(a, new[] { true, true, true, true, false, false }));
        model.AddSupport(new Support(b, new[] { false, true, true, true, false, false }));
        var lc = model.AddLoadCase(new LoadCase("q")
            .Add(new MemberUniformLoad(m1, LoadDirection.GlobalZ, -w))
            .Add(new MemberUniformLoad(m2, LoadDirection.GlobalZ, -w))
            .Add(new MemberUniformLoad(m1, LoadDirection.GlobalY, w))
            .Add(new MemberUniformLoad(m2, LoadDirection.GlobalY, w)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-5 * w * Math.Pow(l, 4) / (384 * eiStrong), r.Displacement(2).Uz, relative: 1e-9);
        Near(5 * w * Math.Pow(l, 4) / (384 * eiWeak), r.Displacement(2).Uy, relative: 1e-9);
        Near(w * l / 2, r.Reaction(1).Fz);
        Assert.True(r.Equilibrium.IsSatisfied());
    }
}
