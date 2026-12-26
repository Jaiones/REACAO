using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using AngleSection = Reacao.Catalogs.Sections.AngleSection;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;
using CompositeConnection = Reacao.Catalogs.Profiles.CompositeConnection;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Dupla cantoneira laminada em T na fachada (NBR 8800:2024: 5.3.5.2 e 5.3.6 na compressão, D.2.4 na flexão, 5.4.3.4
/// no cortante). No catálogo, as abas horizontais ficam embaixo: M_y &gt; 0 comprime a face +z, que é a ponta das abas
/// verticais. A fachada monta a seção e chama as funções da norma, que têm testes próprios.
/// </summary>
public class SteelMemberDesignerDoubleAngleTests
{
    private const double Gap = 0.008;

    private static readonly CodeSteel A36 = new(250e3, 400e3, 200e6, 77e6);

    private static readonly (ProfileCatalog Catalog, CatalogProfile Profile) L = ProfileCatalogs.All
        .SelectMany(c => c.Profiles.Select(p => (Catalog: c, Profile: p)))
        .First(t => t.Profile.Shape == ProfileShape.Angle && t.Catalog.Family(t.Profile.Family).Fabrication == Fabrication.Rolled
            && t.Profile.Section is AngleSection { A: > 0.06 and < 0.08 } a && a.A == a.B);

    private static readonly BuiltUpSections.Angle Angle = Make();

    private static BuiltUpSections.Angle Make()
    {
        var p = L.Profile.Properties;
        var a = (AngleSection)L.Profile.Section;
        return new(p.Area, p.Ix, p.Iy, p.CentroidX, p.CentroidY, p.J, a.A, a.B, a.T, p.Rmin);
    }

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static MemberCheckResult Check(CompositeConnection connection, SectionForces[] stations, Dictionary<string, double>? extra = null, double length = 2)
    {
        var data = new Dictionary<string, double> { ["Separation"] = Gap * 1e3 }; // dados da composta em mm
        foreach (var kv in extra ?? [])
            data[kv.Key] = kv.Value;
        var section = L.Profile.ToCoreSection() with
        {
            Area = 2 * L.Profile.Properties.Area,
            Profile = new CatalogReference(L.Catalog.Name, L.Profile.Designation) { Arrangement = "DoubleTee", Connection = connection.ToString(), Data = data },
        };
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, length, 0, 0);
        var design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = length }, Bottom = new() { UnbracedLength = length } } };
        model.AddMember(new Member(1, a, b, section, SteelGrades.A36.ToCoreMaterial()) { Design = design });
        return Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations)));
    }

    /// <summary>
    /// Torção pequena no banzo de treliça (terça girando com o vento): a dupla cantoneira com presilhas não perde a
    /// verificação. τ = T·t/J de Saint-Venant com J da seção composta (soma das duas cantoneiras), σ = |N|/A, pela soma
    /// de 5.5.2.3 (Timoshenko e Goodier, Teoria da Elasticidade, 3. ed., cap. 10). Achado da frente Testes.
    /// </summary>
    [Fact]
    public void Torcao_pequena_na_dupla_cantoneira_e_verificada_por_Saint_Venant()
    {
        var shape = new CompositeSection(L.Profile, CompositeArrangement.DoubleTee, CompositeConnection.BattenPlates, new CompositeData { Separation = Gap * 1e3, BattenSpacing = 1000 });
        var section = shape.ToCoreSection() with
        {
            Profile = new CatalogReference(L.Catalog.Name, L.Profile.Designation)
            {
                Arrangement = "DoubleTee", Connection = "BattenPlates", Data = new Dictionary<string, double> { ["Separation"] = Gap * 1e3, ["BattenSpacing"] = 1000 },
            },
        };
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 2, 0, 0), section, SteelGrades.A36.ToCoreMaterial())
        {
            Design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = 2 }, Bottom = new() { UnbracedLength = 2 } } },
        });
        var r = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, 40, 0, 0, 0.033, 0, 0), new(2, 40, 0, 0, 0.033, 0, 0)])));

        Assert.DoesNotContain(r.Notes, n => n.Id == "TORCAO_NAO_VERIFICADA");
        var tau = 0.033 * ((AngleSection)L.Profile.Section).T / section.TorsionConstant;
        var expected = Nbr8800Torsion.Stresses(40 / section.Area, tau, A36);
        var torsion = r.Checks.Single(c => c.Id == "nbr8800.torcao");
        Assert.Equal(expected.Verdict!.Utilization, torsion.Utilization, 9);
        Assert.True(torsion.Utilization < 1);
        Assert.Contains(r.Notes, n => n.Id == "TORCAO_SEM_EMPENAMENTO");
        Assert.DoesNotContain(r.Pending(), n => n.Id == PendingChecks.TorsionWarpingUnchecked);
    }

    [Fact]
    public void Soldada_continua_comprime_como_uma_peca()
    {
        var r = Check(CompositeConnection.Welded, [new(0, -50, 0, 0, 0, 0, 0), new(2, -50, 0, 0, 0, 0, 0)]);

        var expected = Nbr8800Compression.Resistance(BuiltUpSections.DoubleAngleT(Angle, Gap), new UnbracedLengths(2, 2, 2), A36).Resistance;
        Assert.Equal(50 / expected, r.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 9);
    }

    [Fact]
    public void Com_presilhas_vale_a_barra_composta()
    {
        var r = Check(CompositeConnection.BattenPlates, [new(0, -50, 0, 0, 0, 0, 0), new(2, -50, 0, 0, 0, 0, 0)], new() { ["BattenSpacing"] = 500 });

        var builtUp = new BuiltUpMember(BuiltUpKind.TwoAnglesT, BuiltUpConnection.WeldedOrPretensioned, 0.5, Angle.MinRadius, 3);
        var expected = Nbr8800Compression.Resistance(BuiltUpSections.DoubleAngleT(Angle, Gap), new UnbracedLengths(2, 2, 2), A36, builtUp).Resistance;
        Assert.Equal(50 / expected, r.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 9);
    }

    /// <summary>
    /// O espaçamento das presilhas reprova a barra, não só aparece na trilha. NBR 8800:2024, 5.3.6.1: ℓ/r_min de uma
    /// cantoneira até 3/4 da maior esbeltez da composta e pelo menos duas ligações intermediárias (ℓ ≤ L/3); na tração,
    /// 5.2.8.2: ℓ/r_min ≤ 300. Conta à mão com as propriedades do catálogo.
    /// </summary>
    [Fact]
    public void Espacamento_das_presilhas_e_verificacao_propria()
    {
        var section = BuiltUpSections.DoubleAngleT(Angle, Gap);
        var overall = Math.Max(2 / section.Rx, 2 / section.Ry);

        var ok = Check(CompositeConnection.BattenPlates, [new(0, -50, 0, 0, 0, 0, 0), new(2, -50, 0, 0, 0, 0, 0)], new() { ["BattenSpacing"] = 500 });
        var u = ok.Checks.Single(c => c.Id == "nbr8800.composta.espacamento").Utilization;
        Assert.Equal(Math.Max(0.5 / Angle.MinRadius / (0.75 * overall), 0.5 / (2.0 / 3)), u, 9);

        // Uma presilha só no meio de 2 m: faltam ligações (ℓ = 1 m > L/3).
        var few = Check(CompositeConnection.BattenPlates, [new(0, -50, 0, 0, 0, 0, 0), new(2, -50, 0, 0, 0, 0, 0)], new() { ["BattenSpacing"] = 1000 });
        Assert.True(few.Checks.Single(c => c.Id == "nbr8800.composta.espacamento").Utilization >= 1.5 - 1e-9);

        // Tracionada, 6 m com solda a cada 5 m: ℓ/r_min acima de 300.
        var pulled = Check(CompositeConnection.IntermittentWeld, [new(0, 50, 0, 0, 0, 0, 0), new(6, 50, 0, 0, 0, 0, 0)], new() { ["WeldSpacing"] = 5000, ["WeldLength"] = 50, ["WeldLeg"] = 5 }, length: 6);
        var t = pulled.Checks.Single(c => c.Id == "nbr8800.composta.espacamento");
        Assert.Equal(5 / Angle.MinRadius / 300, t.Utilization, 9);
        Assert.Equal("5.2.8.2", t.Reference.Item);
        // Trecho de 50 mm com perna de 5 mm: mínimo max(4 · 5; 40) = 40 mm (6.2.6.2.4).
        Assert.Equal(40.0 / 50, pulled.Checks.Single(c => c.Id == "nbr8800.composta.solda").Utilization, 9);
        var shortWeld = Check(CompositeConnection.IntermittentWeld, [new(0, 50, 0, 0, 0, 0, 0), new(2, 50, 0, 0, 0, 0, 0)], new() { ["WeldSpacing"] = 500, ["WeldLength"] = 30, ["WeldLeg"] = 8 });
        Assert.Equal(40.0 / 30, shortWeld.Checks.Single(c => c.Id == "nbr8800.composta.solda").Utilization, 9);
        Assert.Contains(ok.Notes, n => n.Id == "COMPOSTA_LIGACAO_PONTAS");

    }

    /// <summary>
    /// Fluxo de cisalhamento entre as cantoneiras com V_y (NBR 8800:2024, Tabela 9 e 6.5.5), conta à mão: q = V·Q/I com
    /// Q = A·(g/2 + x̄) de uma cantoneira e I = 2·(I_0 + A·(g/2 + x̄)²) (Timoshenko e Gere, Mecânica dos Sólidos, v. 1,
    /// cap. 5, fluxo de cisalhamento); cada trecho de solda leva q·ℓ contra o filete 0,6·0,707·w·ℓ_w·485 MPa/1,35 e o
    /// metal-base 0,6·f_y·t·ℓ_w/1,10. Com presilhas, a força vai na pendência.
    /// </summary>
    [Fact]
    public void Fluxo_de_cisalhamento_entre_as_cantoneiras()
    {
        MemberCheckResult Run(CompositeConnection c, Dictionary<string, double> mm)
        {
            var data = new CompositeData { Separation = Gap * 1e3, WeldSpacing = mm.GetValueOrDefault("WeldSpacing"), WeldLength = mm.GetValueOrDefault("WeldLength"), WeldLeg = mm.GetValueOrDefault("WeldLeg"), BattenSpacing = mm.GetValueOrDefault("BattenSpacing") };
            mm["Separation"] = Gap * 1e3;
            var section = new CompositeSection(L.Profile, CompositeArrangement.DoubleTee, c, data).ToCoreSection() with
            {
                Profile = new CatalogReference(L.Catalog.Name, L.Profile.Designation) { Arrangement = "DoubleTee", Connection = c.ToString(), Data = mm },
            };
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 2, 0, 0), section, SteelGrades.A36.ToCoreMaterial())
            {
                Design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = 2 }, Bottom = new() { UnbracedLength = 2 } } },
            });
            return Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, -20, 15, 0, 0, 0, 0), new(1, -20, 0, 0, 0, 0, 7.5), new(2, -20, -15, 0, 0, 0, 0)])));
        }

        var d = Gap / 2 + Angle.Xc;
        var q = Angle.Area * d;
        var inertia = 2 * (L.Profile.Properties.Iy + Angle.Area * d * d);
        var force = 15 * q / inertia * 0.5;
        var weld = 0.6 * Math.Sqrt(0.5) * 0.005 * 0.06 * 485e3 / 1.35;
        var basePlate = 0.6 * 250e3 * Angle.Thickness * 0.06 / 1.10;
        var welded = Run(CompositeConnection.IntermittentWeld, new() { ["WeldSpacing"] = 500, ["WeldLength"] = 60, ["WeldLeg"] = 5 });
        // I pelo contorno do catálogo contra os eixos paralelos: diferença de arredondamento só.
        Assert.Equal(1.0, welded.Checks.Single(c => c.Id == "nbr8800.composta.fluxo").Utilization / (force / Math.Min(weld, basePlate)), 3);
        Assert.DoesNotContain(welded.Notes, n => n.Id == "COMPOSTA_FLUXO_CISALHAMENTO");

        var battens = Run(CompositeConnection.BattenPlates, new() { ["BattenSpacing"] = 500 });
        var note = Assert.Single(battens.Notes, n => n.Id == "COMPOSTA_FLUXO_CISALHAMENTO");
        Assert.True(PendingChecks.IsPending(note));
        Assert.Contains(force.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), note.Message, StringComparison.Ordinal);
    }

    // Sem o espaçamento, o aviso diz o que falta, não que a disposição não é verificada.
    [Theory]
    [InlineData(CompositeConnection.BattenPlates, "presilhas")]
    [InlineData(CompositeConnection.IntermittentWeld, "soldas")]
    public void Sem_o_espacamento_o_aviso_diz_o_que_falta(CompositeConnection connection, string missing)
    {
        var r = Check(connection, [new(0, -50, 0, 0, 0, 0, 0)]);
        var note = Assert.Single(r.Notes, n => n.Id == "COMPOSTA_SEM_ESPACAMENTO");
        Assert.Contains(missing, note.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Momento_positivo_comprime_a_ponta_das_abas_verticais()
    {
        // Premissa da fachada: no catálogo, as abas horizontais (a mesa do T) ficam embaixo.
        var composite = new CompositeSection(L.Profile, CompositeArrangement.DoubleTee, CompositeConnection.Welded, new CompositeData { Separation = Gap }).Properties;
        Assert.True(composite.CentroidY < composite.Height / 2);

        var r = Check(CompositeConnection.Welded, [new(0, 0, 0, 1, 0, 0, 0), new(1, 0, 0, 0, 0, 0.5, 0), new(2, 0, 0, -1, 0, 0, 0)]);

        var flexure = r.Checks.Single(c => c.Id == "nbr8800.flexao.x");
        Assert.Equal(0.5 / Nbr8800FlexureShapes.DoubleAngle(Angle, Gap, A36, 2, stemTipCompressed: true).Resistance, flexure.Utilization, 9);
        Assert.Equal(1 / Nbr8800Shear.DoubleAngle(Angle, A36).Resistance, r.Checks.Single(c => c.Id == "nbr8800.cortante.abas").Utilization, 9);
    }

    [Fact]
    public void Banzo_de_trelica_com_M_z_e_V_y_verifica_o_eixo_de_simetria()
    {
        // Caso da thread de testes: banzo comprimido com um M_z pequeno do modelo; antes era recusado (T_EIXO_DA_ALMA).
        var r = Check(CompositeConnection.Welded, [new(0, -100, 0.2, 0, 0, 0, 0.1), new(2, -100, 0.2, 0, 0, 0, -0.1)]);

        Assert.DoesNotContain(r.Notes, n => n.Id == "T_EIXO_DA_ALMA");
        var minor = Nbr8800FlexureShapes.DoubleAngleMinorAxis(Angle, Gap, A36, 2);
        Assert.Equal(0.1 / minor.Resistance, r.Checks.Single(c => c.Id == "nbr8800.flexao.y").Utilization, 9);
        Assert.Equal(0.2 / Nbr8800Shear.DoubleAngleFlange(Angle, A36).Resistance, r.Checks.Single(c => c.Id == "nbr8800.cortante.mesa").Utilization, 9);
        Assert.Contains(r.Checks, c => c.Id == "nbr8800.interacao");
    }

    [Fact]
    public void Eixo_de_simetria_pela_mesa_do_I_com_Z_das_duas_cantoneiras()
    {
        // Solução fechada: abas compactas (b/t ≤ 0,38·√(E/f_y) = 10,7) e eixo de simetria mais rígido que x: sem FLT
        // curta, M_Rd = min(Z·f_y; 1,5·W·f_y)/γ_a1 com Z = 2·A·(a/2 + x̄) e W = I_y/(b + a/2).
        var a = new BuiltUpSections.Angle(Area: 9.4e-4, Ix: 4.5e-7, Iy: 4.5e-7, Xc: 0.0179, Yc: 0.0179, J: 1.9e-8, VerticalLeg: 0.0635, HorizontalLeg: 0.0635, Thickness: 0.00794, MinRadius: 0.0125);
        var section = BuiltUpSections.DoubleAngleT(a, Gap);
        var z = 2 * a.Area * (Gap / 2 + a.Xc);
        var w = section.Iy / (a.HorizontalLeg + Gap / 2);
        var r = Nbr8800FlexureShapes.DoubleAngleMinorAxis(a, Gap, A36, 0.01);

        Assert.True(section.Iy > section.Ix);
        Assert.Equal(Math.Min(z, 1.5 * w) * 250e3 / 1.10, r.Resistance, 6);
    }

    [Fact]
    public void Ligacao_generica_ou_outra_disposicao_volta_nao_verificada()
    {
        var r = Check(CompositeConnection.Generic, [new(0, -50, 0, 0, 0, 0, 0)]);

        Assert.Contains(r.Notes, n => n.Id == "SECAO_PENDENTE");
    }
}
