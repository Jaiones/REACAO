using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Fachada de dimensionamento pela NBR 8800:2024 (roteiro 4.1a). A fachada só escolhe a envoltória e chama as funções
/// da norma, que têm testes próprios (SteelDesignTests e seguintes); aqui se confere que o pior caso é o certo e que o
/// aproveitamento é o da função chamada direto. Esforços da viga biapoiada: M = qL²/8 no meio e V = qL/2 nas pontas
/// (solução fechada, Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
/// </summary>
public class SteelMemberDesignerTests
{
    private static readonly CatalogProfile W460 = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();

    private sealed class Forces(Dictionary<(int, string), SectionForces[]> data, params DesignCombination[] combinations) : IDesignForces
    {
        public Func<string, double?>? Deflections { get; init; }

        public Func<string, double, SectionForces?>? At { get; init; }

        public IReadOnlyList<DesignCombination> Combinations => combinations;

        public bool? SecondOrder { get; init; }

        public (double B2, Reacao.Codes.Stability.SwayClass Class)? Displaceability { get; init; }

        public double? Deflection(int memberId, string combination) => Deflections?.Invoke(combination);

        public Func<string, (double Z, double Y)?>? Local { get; init; }

        public (double Z, double Y)? DeflectionLocal(int memberId, string combination) => Local?.Invoke(combination);

        public Func<string, double, SectionForces?>? CaseAt { get; init; }

        public SectionForces? CaseForcesAt(int memberId, string loadCase, double x) => CaseAt?.Invoke(loadCase, x);

        public SectionForces? ForcesAt(int memberId, string combination, double x) => At?.Invoke(combination, x);

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            data.TryGetValue((memberId, combination), out var s) ? s : [];
    }

    private static (StructuralModel Model, Member Member) Beam(CatalogProfile profile, MemberDesign? design = null, Material? material = null)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 0);
        var m = model.AddMember(new Member(1, a, b, profile.ToCoreSection(), material ?? SteelGrades.A572Grade50.ToCoreMaterial()) { Design = design });
        return (model, m);
    }

    private static Reacao.Codes.Nbr.ISection Codes(CatalogProfile profile)
    {
        var s = (Reacao.Catalogs.Sections.ISection)profile.Section;
        var q = profile.Properties;
        return new(s.D, s.Bf, s.Tf, s.Tw, s.D - 2 * s.Tf - 2 * s.R, q.Area, q.Ix, q.Iy, q.J, q.Wx, q.Zx);
    }

    private static readonly CodeSteel A572 = new(345e3, 450e3, 200e6, 77e6);

    /// <summary>
    /// Viga mista pelo critério da barra, no exemplo de Pfeil, Estruturas de Aço, 8. ed., Problema 10.5.1 (p. 290-293):
    /// W 460 × 52 em MR250, vão 9 m, vigas a 2,8 m, laje maciça de 10 cm, f_ck = 20 MPa, 31 conectores Ø 15,9 por
    /// meio vão (interação completa): M_Rd = 450 kN·m. O E_c secante da NBR 6118:2023 para C20 é 21 287 MPa, o mesmo
    /// do livro. M_Sd = 306 kN·m no meio do vão.
    /// </summary>
    [Fact]
    public void Viga_mista_pelo_criterio_resiste_ao_momento_positivo_com_a_laje()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 9, 0, 0);
        var options = new Dictionary<string, string>
        {
            [CompositeBeamKeys.SlabThickness] = "0.10",
            [CompositeBeamKeys.Fck] = "20",
            [CompositeBeamKeys.BeamSpacing] = "2.8",
            [CompositeBeamKeys.StudCount] = "31",
            [CompositeBeamKeys.StudDiameter] = "0.0159",
        };
        model.AddMember(new Member(1, a, b, W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
            Criterion = new CriterionLink("viga de piso") { Options = options },
        });
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 136, 0, 0, 0), new(4.5, 0, 0, 0, 0, 306, 0), new(9, 0, 0, -136, 0, 0, 0)] }, new DesignCombination("ELU", true));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        var mixed = r.Checks.Single(c => c.Id == "nbr8800.mista");
        var rd = 306 / mixed.Utilization;
        Assert.InRange(rd, 445, 455);
        var expected = Nbr8800CompositeBeam.Resistance(new CompositeBeam(Codes(W460), new CodeSteel(250e3, 400e3, 200e6, 77e6),
            new CompositeSlab(0.10, 20e3, 21.287e6), 9, 1.4, 1.4, new StudConnector(0.0159, 415e3), 31, false)).Resistance;
        Assert.Equal(expected, rd, 0);
        Assert.DoesNotContain(r.Checks, c => c.Id == "nbr8800.flexao.x");
        Assert.DoesNotContain(r.Notes, n => n.Id == "VIGA_MISTA_NAO_ESCORADA");
        Assert.Contains(r.Notes, n => n.Id == "VIGA_MISTA_OMISSOES");

        // Cisalhamento longitudinal (conta à mão em SteelDesignLimitsTests.SlabLongitudinalShear): v_Sd = 295,3 kN/m pede
        // (295,3 − 132,6)/434,8 = 3,7 cm²/m nos dois lados, abaixo do mínimo de 0,2 % (4 cm²/m), então 2 cm²/m cruzando a viga.
        Assert.Contains("2 cm²/m", r.Notes.Single(n => n.Id == "VIGA_MISTA_OMISSOES").Message);
        Assert.DoesNotContain(r.Checks, c => c.Id == "nbr8800.mista.costura");
        MemberCheckResult With(string steel)
        {
            options[CompositeBeamKeys.TransverseSteel] = steel;
            return Assert.Single(new SteelMemberDesigner().Check(model, forces));
        }

        Assert.Equal(295.3 / 350.0, With("2.5").Checks.Single(c => c.Id == "nbr8800.mista.costura").Utilization, 0.01);
        Assert.False(With("1.9").Checks.Single(c => c.Id == "nbr8800.mista.costura").Ok);
        options.Remove(CompositeBeamKeys.TransverseSteel);

        // Não escorada (L.5.1.2-g, -j): o perfil sozinho, biapoiado, com o peso próprio (1,25), a laje fresca de 10 cm
        // (25 kN/m³, 1,4) e 1 kN/m² de construção (1,5) na faixa de 2,8 m; laje maciça não trava a mesa: L_b = 9 m e
        // C_b = 12,5/11 da carga uniforme (5.4.2.3). Nesse vão o W 460 sozinho não passa.
        var q = 1.25 * 78.5 * W460.Properties.Area + (1.4 * 25 * 0.10 + 1.5 * 1.0) * 2.8;
        var construction = r.Checks.Single(c => c.Id == "nbr8800.mista.construcao");
        Assert.Equal(q * 81 / 8 / Nbr8800Flexure.Resistance(Codes(W460), new CodeSteel(250e3, 400e3, 200e6, 77e6), 9, 12.5 / 11).Resistance, construction.Utilization, 9);
        Assert.True(construction.Utilization > 1);
        Assert.Equal(CheckStatus.Fails, r.Status);
    }

    /// <summary>
    /// Nota da ordem da análise (NBR 8800:2024, 4.9.4 e Anexo D): com P-Delta não há nota; na análise linear, a nota diz o
    /// que conferir; sem a informação da fonte, fica a nota genérica.
    /// </summary>
    [Fact]
    public void Nota_da_ordem_da_analise_depende_de_como_os_esforcos_foram_calculados()
    {
        var (model, _) = Beam(W460, new MemberDesign { Role = MemberRole.Beam });
        var data = new Dictionary<(int, string), SectionForces[]> { [(1, "ELU")] = [new(0, 0, 0, 10, 0, 0, 0), new(3, 0, 0, 0, 0, 15, 0), new(6, 0, 0, -10, 0, 0, 0)] };
        string[] Ids(bool? order) => new SteelMemberDesigner().Check(model, new Forces(data, new DesignCombination("ELU", true)) { SecondOrder = order })
            .Single().Notes.Select(n => n.Id).ToArray();

        Assert.DoesNotContain(Ids(true), id => id is "ESFORCOS_DA_ANALISE" or "ESFORCOS_DE_1A_ORDEM");
        Assert.Contains("ESFORCOS_DE_1A_ORDEM", Ids(false));
        Assert.DoesNotContain("ESFORCOS_DA_ANALISE", Ids(false));
        Assert.Contains("ESFORCOS_DA_ANALISE", Ids(null));
        // Viga horizontal de piso sem laje: vibração pendente; fadiga genérica não aparece mais.
        Assert.Contains("VIBRACAO_NAO_VERIFICADA", Ids(null));
        Assert.DoesNotContain("FADIGA_NAO_VERIFICADA", Ids(null));

        // Com a deslocabilidade calculada (4.10.4): média vira pendência; pequena fica em nota com o valor.
        IReadOnlyList<CriteriaIssue> NotesOf((double, Reacao.Codes.Stability.SwayClass) sway) =>
            new SteelMemberDesigner().Check(model, new Forces(data, new DesignCombination("ELU", true)) { SecondOrder = false, Displaceability = sway }).Single().Notes;
        var medium = NotesOf((1.25, Reacao.Codes.Stability.SwayClass.Medium));
        Assert.Contains(medium, n => n.Id == "ESFORCOS_SEM_2A_ORDEM" && PendingChecks.IsPending(n) && n.Message.Contains("1,25"));
        var small = NotesOf((1.05, Reacao.Codes.Stability.SwayClass.Small));
        Assert.Contains(small, n => n.Id == "ESFORCOS_DE_1A_ORDEM" && !PendingChecks.IsPending(n) && n.Message.Contains("1,05"));
        Assert.DoesNotContain(small, n => n.Id == "ESFORCOS_SEM_2A_ORDEM");

        // B_2 recusado numa combinação (instável em 1ª ordem): pendência, nunca "1ª ordem aceita".
        var refused = NotesOf((double.PositiveInfinity, Reacao.Codes.Stability.SwayClass.Large));
        Assert.Contains(refused, n => n.Id == "ESFORCOS_SEM_2A_ORDEM" && PendingChecks.IsPending(n) && n.Message.Contains("sem valor finito"));

        // Pilar de pequena deslocabilidade com N_Sd acima de 0,5·A·f_y (4.10.7.1.4 a): pendência.
        var (cm, _) = Beam(W460, new MemberDesign { Role = MemberRole.Column });
        var squash = W460.Properties.Area * 345e3;
        var col = new Dictionary<(int, string), SectionForces[]> { [(1, "ELU")] = [new(0, -0.6 * squash, 0, 0, 0, 0, 0), new(6, -0.6 * squash, 0, 0, 0, 0, 0)] };
        var heavy = new SteelMemberDesigner().Check(cm, new Forces(col, new DesignCombination("ELU", true)) { SecondOrder = false, Displaceability = (1.05, Reacao.Codes.Stability.SwayClass.Small) }).Single();
        Assert.Contains(heavy.Notes, n => n.Id == "ESFORCOS_SEM_2A_ORDEM" && n.Message.Contains("0,60"));

        // Viga inclinada (cobertura): sem a nota de vibração de piso.
        var roof = new StructuralModel();
        var a = roof.AddNode(1, 0, 0, 0);
        var b = roof.AddNode(2, 6, 0, 0.6);
        roof.AddMember(new Member(1, a, b, W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var rafter = new SteelMemberDesigner().Check(roof, new Forces(data, new DesignCombination("ELU", true))).Single();
        Assert.DoesNotContain(rafter.Notes, n => n.Id == "VIBRACAO_NAO_VERIFICADA");
    }

    /// <summary>
    /// Rigidez da viga mista na análise: I_ef/I_a com o I_ef de curta duração da mesma conta da verificação
    /// (NBR 8800:2024, L.5.2.2.1). Sem o critério, ou com o perfil deitado, fica a rigidez do perfil.
    /// </summary>
    [Fact]
    public void Viga_mista_da_a_rigidez_da_secao_mista_para_a_analise()
    {
        var model = new StructuralModel();
        var options = new Dictionary<string, string>
        {
            [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.Fck] = "20", [CompositeBeamKeys.BeamSpacing] = "2.8",
            [CompositeBeamKeys.StudCount] = "31", [CompositeBeamKeys.StudDiameter] = "0.0159",
        };
        var beam = model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 9, 0, 0), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Criterion = new CriterionLink("viga de piso") { Options = options },
        });
        var expected = Nbr8800CompositeBeam.Resistance(new CompositeBeam(Codes(W460), new CodeSteel(250e3, 400e3, 200e6, 77e6),
            new CompositeSlab(0.10, 20e3, 21.287e6), 9, 1.4, 1.4, new StudConnector(0.0159, 415e3), 31, false)).EffectiveInertia / W460.Properties.Ix;

        var factor = SteelMemberDesigner.CompositeBendingFactor(model, beam);
        Assert.NotNull(factor);
        Assert.Equal(expected, factor!.Value, 3);
        Assert.InRange(factor.Value, 1.5, 5);

        var plain = model.AddMember(new Member(2, model.GetNode(2), model.AddNode(3, 18, 0, 0), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial()));
        Assert.Null(SteelMemberDesigner.CompositeBendingFactor(model, plain));
        var lying = model.AddMember(new Member(3, model.GetNode(3), model.AddNode(4, 27, 0, 0), W460.ToCoreSection() with { AxisOnLocalY = SectionAxis.Y }, SteelGrades.MR250.ToCoreMaterial())
        {
            Criterion = new CriterionLink("viga de piso") { Options = options },
        });
        Assert.Null(SteelMemberDesigner.CompositeBendingFactor(model, lying));
    }

    [Fact]
    public void Viga_mista_com_momento_maximo_no_terco_conta_os_conectores_ate_o_terco()
    {
        // Vigas secundárias nos terços: o momento é máximo de 3 a 6 m e só os conectores do apoio ao terço contam
        // (L.6.3.1.1.2): 14·3/4,5 = 9,3, arredondado para 9 (achado da ponte OpenSees com modelo de fibras).
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 9, 0, 0), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
            Criterion = new CriterionLink("viga de piso")
            {
                Options = new Dictionary<string, string>
                {
                    [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.Fck] = "20", [CompositeBeamKeys.BeamSpacing] = "2.8",
                    [CompositeBeamKeys.StudCount] = "14", [CompositeBeamKeys.StudDiameter] = "0.019",
                },
            },
        });
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 100, 0, 0, 0), new(3, 0, 0, 0, 0, 300, 0), new(4.5, 0, 0, 0, 0, 300, 0), new(6, 0, 0, 0, 0, 300, 0), new(9, 0, 0, -100, 0, 0, 0)] },
            new DesignCombination("ELU", true));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        var expected = Nbr8800CompositeBeam.Resistance(new CompositeBeam(Codes(W460), new CodeSteel(250e3, 400e3, 200e6, 77e6),
            new CompositeSlab(0.10, 20e3, 21.287e6), 9, 1.4, 1.4, new StudConnector(0.019, 415e3), 9, false)).Resistance;
        Assert.Equal(expected, 300 / r.Checks.Single(c => c.Id == "nbr8800.mista").Utilization, 0);
        Assert.Contains(r.Notes, n => n.Id == "VIGA_MISTA_CONECTORES");
        // Estados-limite que a barra não verifica aparecem na ficha, em vez de sumir.
        Assert.Contains(r.Notes, n => n.Id == "VIGA_MISTA_OMISSOES");
        Assert.DoesNotContain(r.Notes, n => n.Id == "FORCAS_LOCALIZADAS_NAO_VERIFICADAS"); // sem nós de apoio nem cargas concentradas no vão
        Assert.DoesNotContain(r.Notes, n => n.Id == "FADIGA_NAO_VERIFICADA"); // sem ponte nem chaves fatigue.*, viga de prédio não leva a nota genérica
    }

    [Fact]
    public void Viga_mista_em_peca_mede_o_momento_maximo_na_peca()
    {
        // Viga principal de 9 m dividida nas secundárias dos terços (peça de 3 barras, ADR 00197): a barra do meio tem
        // momento constante e, medida sozinha, achava o máximo a 0 m do momento nulo (1 conector). Na peça o patamar
        // começa a 3 m do apoio: 14·3/4,5 = 9,3 → 9 conectores (L.6.3.1.1.2), como no teste da barra inteira acima.
        var model = new StructuralModel();
        var options = new Dictionary<string, string>
        {
            [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.Fck] = "20", [CompositeBeamKeys.BeamSpacing] = "2.8",
            [CompositeBeamKeys.StudCount] = "14", [CompositeBeamKeys.StudDiameter] = "0.019",
        };
        for (var i = 1; i <= 4; i++)
            model.AddNode(i, 3 * (i - 1), 0, 0);
        for (var i = 1; i <= 3; i++)
            model.AddMember(new Member(i, model.Nodes.First(n => n.Id == i), model.Nodes.First(n => n.Id == i + 1), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
            {
                Design = new MemberDesign { Role = MemberRole.Beam },
                Criterion = new CriterionLink("viga principal") { Options = options },
            });
        model.SetPiece(new MemberPiece("V1", [1, 2, 3]));
        var forces = new Forces(new()
        {
            [(1, "ELU")] = [new(0, 0, 0, 100, 0, 0, 0), new(3, 0, 0, 100, 0, 300, 0)],
            [(2, "ELU")] = [new(0, 0, 0, 0, 0, 300, 0), new(1.5, 0, 0, 0, 0, 300, 0), new(3, 0, 0, 0, 0, 300, 0)],
            [(3, "ELU")] = [new(0, 0, 0, -100, 0, 300, 0), new(3, 0, 0, -100, 0, 0, 0)],
        }, new DesignCombination("ELU", true));

        var middle = new SteelMemberDesigner().Check(model, forces, [2]).Single();

        var expected = Nbr8800CompositeBeam.Resistance(new CompositeBeam(Codes(W460), new CodeSteel(250e3, 400e3, 200e6, 77e6),
            new CompositeSlab(0.10, 20e3, 21.287e6), 9, 1.4, 1.4, new StudConnector(0.019, 415e3), 9, false)).Resistance;
        Assert.Equal(expected, 300 / middle.Checks.Single(c => c.Id == "nbr8800.mista").Utilization, 0);
    }

    [Fact]
    public void Viga_mista_tem_flecha_pela_inercia_efetiva_de_longa_duracao()
    {
        // NBR 8800:2024, L.5.2.2: a flecha do modelo (perfil sozinho) vezes I_a/I_ef,ℓ, com o I_ef,ℓ da própria trilha da
        // viga mista (α_E triplicado, L.5.2.1). W 460 x 52, 9 m, Pfeil 10.5.1; δ_a = 5·q·L⁴/(384·E·I_a) com q = 15 kN/m.
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 9, 0, 0), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new() { Total = new(Ratio: 350) } },
            Criterion = new CriterionLink("viga de piso")
            {
                Options = new Dictionary<string, string>
                {
                    [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.Fck] = "20", [CompositeBeamKeys.BeamSpacing] = "2.8",
                    [CompositeBeamKeys.StudCount] = "31", [CompositeBeamKeys.StudDiameter] = "0.0159",
                },
            },
        });
        var delta = 5 * 15 * Math.Pow(9, 4) / (384 * 200e6 * W460.Properties.Ix);
        // A análise (Timoshenko) soma a parcela de cortante da alma, q·L²/(8·G·A_v), que a laje não muda.
        var shear = 15 * 9.0 * 9.0 / (8 * SteelGrades.MR250.ShearModulus * W460.ToCoreSection(shearDeformation: true).ShearAreaZ);
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 136, 0, 0, 0), new(4.5, 0, 0, 0, 0, 306, 0), new(9, 0, 0, -136, 0, 0, 0)] },
            new DesignCombination("ELU", true), new DesignCombination("ELS", false))
        { Deflections = c => c == "ELS" ? -(delta + shear) : null };

        var r = new SteelMemberDesigner().Check(model, forces).Single();

        var mixed = Nbr8800CompositeBeam.Resistance(new CompositeBeam(Codes(W460), new CodeSteel(250e3, 400e3, 200e6, 77e6),
            new CompositeSlab(0.10, 20e3, 21.287e6), 9, 1.4, 1.4, new StudConnector(0.0159, 415e3), 31, false));
        Assert.True(mixed.EffectiveInertiaLongTerm > W460.Properties.Ix);
        var check = r.Checks.Single(c => c.Id == "nbr8800.flecha.total");
        Assert.Equal((delta * W460.Properties.Ix / mixed.EffectiveInertiaLongTerm + shear) / (9.0 / 350), check.Utilization, 4); // E_c do livro arredondado
        Assert.Contains(r.Notes, n => n.Id == "VIGA_MISTA_FLECHA");
    }

    [Fact]
    public void Limite_de_esbeltez_da_tracao_pode_vir_do_responsavel_tecnico()
    {
        // NBR 8800:2024, 5.2.8.1 recomenda L/r ≤ 300 e 5.2.8.3 deixa outro limite ao responsável técnico. W 460 x 52 tracionado
        // de 12 m: L/r = 12/r_y passa de 300; com o limite de 400 do critério, o aproveitamento é (12/r_y)/400 (5.2.8.3).
        StructuralModel Tie(Dictionary<string, string>? options)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 12, 0, 0), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
            {
                Design = new MemberDesign { Role = MemberRole.Tie },
                Criterion = options is null ? null : new CriterionLink("contravento") { Options = options },
            });
            return model;
        }

        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 500, 0, 0, 0, 0, 0), new(12, 500, 0, 0, 0, 0, 0)] }, new DesignCombination("ELU", true));
        var ratio = 12 / Math.Sqrt(W460.Properties.Iy / W460.Properties.Area);
        Assert.InRange(ratio, 300, 400);

        var standard = Assert.Single(new SteelMemberDesigner().Check(Tie(null), forces)).Checks.Single(c => c.Id == "nbr8800.esbeltez");
        Assert.Equal(ratio / 300, standard.Utilization, 6);
        Assert.Equal("5.2.8.1", standard.Reference.Item);

        var adopted = Assert.Single(new SteelMemberDesigner().Check(Tie(new() { [SlendernessKeys.Tension] = "400" }), forces)).Checks.Single(c => c.Id == "nbr8800.esbeltez");
        Assert.Equal(ratio / 400, adopted.Utilization, 6);
        Assert.Equal("5.2.8.3", adopted.Reference.Item);
    }

    /// <summary>
    /// NBR 8800:2024, 5.2.8.1: o 300 é recomendação para barra tracionada. A viga de pórtico de 12 m (W 460 x 52,
    /// L/r_y ≈ 392) com N = +3 kN da ação de pórtico (bem abaixo de 5% de N_t,Rd) não reprova pela esbeltez: fica a nota
    /// com o L/r. Com o limite posto no critério (5.2.8.3), reprova. Com N = −3 kN, a viga é comprimida e o 200 de
    /// 5.3.7.1 reprova (decisão do João de 22/12).
    /// </summary>
    [Fact]
    public void Esbeltez_recomendada_vira_nota_com_forca_axial_desprezivel()
    {
        StructuralModel Frame(Dictionary<string, string>? options)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 12, 0, 0), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
            {
                Design = new MemberDesign { Role = MemberRole.Beam },
                Criterion = options is null ? null : new CriterionLink("viga") { Options = options },
            });
            return model;
        }

        Forces Axial(double n) => new(new() { [(1, "ELU")] = [new(0, n, 0, 5, 0, 0, 0), new(6, n, 0, 0, 0, 15, 0), new(12, n, 0, -5, 0, 0, 0)] }, new DesignCombination("ELU", true));
        var forces = Axial(3);
        var r = Assert.Single(new SteelMemberDesigner().Check(Frame(null), forces));
        Assert.True(r.Checks.Single(c => c.Id == "nbr8800.tracao").Utilization < SteelMemberDesigner.NegligibleAxial);
        Assert.DoesNotContain(r.Checks, c => c.Id == "nbr8800.esbeltez");
        var note = Assert.Single(r.Notes, n => n.Id == "ESBELTEZ_FORCA_AXIAL_DESPREZIVEL");
        Assert.Contains((12 / W460.Properties.Ry).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture), note.Message);
        Assert.NotEqual(CheckStatus.Fails, r.Status);

        var adopted = Assert.Single(new SteelMemberDesigner().Check(Frame(new() { [SlendernessKeys.Tension] = "300" }), forces));
        Assert.True(adopted.Checks.Single(c => c.Id == "nbr8800.esbeltez").Utilization > 1);

        var compressed = Assert.Single(new SteelMemberDesigner().Check(Frame(null), Axial(-3)));
        Assert.True(compressed.Checks.Single(c => c.Id == "nbr8800.esbeltez").Utilization > 1);
        Assert.DoesNotContain(compressed.Notes, n => n.Id == "ESBELTEZ_FORCA_AXIAL_DESPREZIVEL");
    }

    [Fact]
    public void Viga_mista_com_compressao_residual_nao_reprova_na_esbeltez_do_eixo_fraco()
    {
        // NBR 8800:2024, 5.3.4 e Anexo L: W 460 x 52 mista, 9 m. Sem a laje, L/r_y = 9/0,0306 ≈ 294 > 200 reprovaria a
        // barra por um N = −2 kN de resíduo do modelo; a mesa presa à laje impede o eixo fraco e só conta
        // L/r_x = 9/0,1838 ≈ 49 (achado do prédio de aço com laje mista, thread Testes).
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 9, 0, 0), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
            Criterion = new CriterionLink("viga de piso")
            {
                Options = new Dictionary<string, string>
                {
                    [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.Fck] = "20", [CompositeBeamKeys.BeamSpacing] = "2.8",
                    [CompositeBeamKeys.StudCount] = "31", [CompositeBeamKeys.StudDiameter] = "0.0159",
                },
            },
        });
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, -2, 0, 136, 0, 0, 0), new(4.5, -2, 0, 0, 0, 306, 0), new(9, -2, 0, -136, 0, 0, 0)] }, new DesignCombination("ELU", true));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        var slender = r.Checks.Single(c => c.Id == "nbr8800.esbeltez");
        var rx = Math.Sqrt(W460.Properties.Ix / W460.Properties.Area);
        Assert.Equal(9 / rx / 200, slender.Utilization, 6);
    }

    [Fact]
    public void Viga_de_piso_com_massa_do_piso_verifica_a_vibracao_pelo_caminhar()
    {
        // NBR 8800:2024, Anexo I (I.2.2 a I.2.4, Tabela I.1, modo A; I.1.7 com E_c = 38 GPa), contas à mão: W 460 x 52
        // mista com laje maciça de 10 cm, vão 9 m, vigas a 2,8 m, piso de 27 m, m = 350 kg/m², β = 0,02, a_lim = 0,05.
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 9, 0, 0), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
            Criterion = new CriterionLink("piso")
            {
                Options = new Dictionary<string, string>
                {
                    [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.BeamSpacing] = "2.8", [CompositeBeamKeys.StudCount] = "20",
                    [VibrationKeys.FloorMass] = "350", [VibrationKeys.FloorWidth] = "27",
                },
            },
        });
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 50, 0, 0, 0), new(4.5, 0, 0, 0, 0, 100, 0), new(9, 0, 0, -50, 0, 0, 0)] },
            new DesignCombination("ELU", true));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        var p = W460.Properties;
        double d = 0.450, alpha = 200.0 / 38, bef = Math.Min(9.0 / 4, 2.8), tc = 0.10;
        var ac = bef * tc / alpha;
        var y = (p.Area * d / 2 + ac * (d + tc / 2)) / (p.Area + ac);
        var ib = p.Ix + p.Area * Math.Pow(d / 2 - y, 2) + ac * tc * tc / 12 + ac * Math.Pow(d + tc / 2 - y, 2);
        var isl = tc * tc * tc / 12 / alpha;
        var delta = 350 * 9.81 * 2.8 / (384 * 200e9) * (5 * Math.Pow(9, 4) / ib + Math.Pow(2.8, 3) / isl) * 1000;
        var f0 = 18 / Math.Sqrt(delta);
        var bb = Math.Min(2 * 9 * Math.Pow(isl * 2.8 / ib, 0.25), 18);
        var ap = 0.55 * 750 * Math.Exp(-0.35 * f0) / (2 * 0.5 * 350 * 9 * bb * 0.02);
        var check = Assert.Single(r.Checks, c => c.Id == "nbr8800.vibracao");
        Assert.Equal(f0, check.Trail.Find("nbr8800.vibracao.f0")!.Value, 6);
        Assert.Equal(ap, check.Trail.Value, 6);
        Assert.Equal(Math.Max(ap / 0.05, 3 / f0), check.Utilization, 6);
        Assert.DoesNotContain(r.Notes, n => n.Id == "VIBRACAO_NAO_VERIFICADA");
    }

    [Fact]
    public void Massa_do_piso_da_vibracao_sai_dos_casos_do_modelo()
    {
        // NBR 8800:2024, I.1.5: combinação frequente com ψ = 0,1 na sobrecarga. G = 7 kN/m e Q = 8,4 kN/m na viga, vigas a
        // 2,8 m: (7 + 0,1·8,4)/2,8 = 2,8 kN/m², m = 2800/9,81 = 285,4 kg/m² (conta à mão).
        var model = new StructuralModel();
        var beam = model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 9, 0, 0), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
            Criterion = new CriterionLink("piso")
            {
                Options = new Dictionary<string, string>
                {
                    [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.BeamSpacing] = "2.8", [CompositeBeamKeys.StudCount] = "20",
                    [VibrationKeys.FloorWidth] = "27",
                },
            },
        });
        model.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent }).Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -7));
        model.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable }).Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -8.4));
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 50, 0, 0, 0), new(4.5, 0, 0, 0, 0, 100, 0), new(9, 0, 0, -50, 0, 0, 0)] },
            new DesignCombination("ELU", true));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        var delta = Assert.Single(r.Checks, c => c.Id == "nbr8800.vibracao").Trail.Find("nbr8800.vibracao.delta")!;
        Assert.Equal(2800 / 9.81, delta.Symbols.Single(s => s.Name == "m").Value, 6);
        Assert.Contains("casos do modelo", delta.Comment);
    }

    [Fact]
    public void Viga_principal_sem_carga_distribuida_fica_fora_da_vibracao_do_piso()
    {
        // NBR 8800:2024, Anexo I (modo das vigas secundárias): a viga que só recebe outras vigas nos nós não leva a laje; sem
        // carga distribuída nela, a massa sairia só do peso próprio. Nem verificação nem nota de "não verificada".
        var model = new StructuralModel();
        var beam = model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 9, 0, 0), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
            Criterion = new CriterionLink("piso")
            {
                Options = new Dictionary<string, string>
                {
                    [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.BeamSpacing] = "8", [CompositeBeamKeys.StudCount] = "20",
                    [VibrationKeys.FloorWidth] = "27",
                },
            },
        });
        model.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent });
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 50, 0, 0, 0), new(4.5, 0, 0, 0, 0, 100, 0), new(9, 0, 0, -50, 0, 0, 0)] },
            new DesignCombination("ELU", true));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        Assert.DoesNotContain(r.Checks, c => c.Id == "nbr8800.vibracao");
        Assert.DoesNotContain(r.Notes, n => n.Id == "VIBRACAO_NAO_VERIFICADA");
        _ = beam;
    }

    [Fact]
    public void Torcao_na_viga_mista_interage_com_a_flexao_da_secao_mista()
    {
        // NBR 8800:2024, 5.5.2.2 (interação com a torção): na viga mista, a flexão entra pelo aproveitamento da seção mista, e
        // não pelas tensões do perfil sozinho com o momento inteiro (que reprovava secundária mista com torque de resíduo).
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 9, 0, 0), W460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
            Criterion = new CriterionLink("piso")
            {
                Options = new Dictionary<string, string>
                {
                    [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.BeamSpacing] = "2.8", [CompositeBeamKeys.StudCount] = "20",
                },
            },
        });
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 150, 0.02, 0, 0), new(4.5, 0, 0, 0, 0.02, 340, 0), new(9, 0, 0, -150, 0.02, 0, 0)] },
            new DesignCombination("ELU", true));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        var step = Assert.Single(r.Checks, c => c.Id == "nbr8800.torcao").Trail;
        Assert.Equal("nbr8800.torcao.interacao", step.Id);
        double S(string n) => step.Symbols.Single(x => x.Name == n).Value;
        var um = r.Checks.Where(c => c.Id == "nbr8800.mista" || c.Id.StartsWith("nbr8800.flexao", StringComparison.Ordinal)).Max(c => c.Utilization);
        var fy = SteelGrades.MR250.Fy;
        var expected = um + S("σ_w") / (fy / 1.10) + Math.Pow(S("V_Sd/V_Rd") + S("τ_T") / (0.6 * fy / 1.10), 2);
        Assert.Equal(expected, step.Value, 9);
        Assert.Equal(um, S("M_Sd/M_Rd"), 9);
        // Pelas tensões do perfil sozinho, M/W_x passaria de f_y/γ_a1; pela seção mista, atende.
        Assert.True(340 / W460.Properties.Wx > fy / 1.10);
        Assert.True(step.Value < 1);
    }

    [Fact]
    public void Viga_mista_sem_distancia_entre_vigas_volta_com_o_campo_que_falta()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 0);
        model.AddMember(new Member(1, a, b, W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Criterion = new CriterionLink("x") { Options = new Dictionary<string, string> { [CompositeBeamKeys.SlabThickness] = "0.1", [CompositeBeamKeys.StudCount] = "10" } },
        });
        var forces = new Forces(new() { [(1, "ELU")] = [new(3, 0, 0, 0, 0, 100, 0)] }, new DesignCombination("ELU", true));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        var issue = Assert.Single(r.Notes, n => n.Id == "VIGA_MISTA_CRITERIO");
        Assert.Contains(CompositeBeamKeys.BeamSpacing, issue.Message);
    }

    [Fact]
    public void Viga_biapoiada_governa_a_flexao_no_meio_da_combinacao_maior()
    {
        var (model, _) = Beam(W460, new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 1.5 }, Bottom = new() { UnbracedLength = 1.5 } } });
        SectionForces[] Span(double q) => [new(0, 0, 0, q * 3, 0, 0, 0), new(3, 0, 0, 0, 0, q * 36 / 8, 0), new(6, 0, 0, -q * 3, 0, 0, 0)];
        var forces = new Forces(new() { [(1, "ELU1")] = Span(20), [(1, "ELU2")] = Span(40), [(1, "ELS")] = Span(100) },
            new("ELU1", true), new("ELU2", true), new("ELS", false));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        var flexure = r.Checks.Single(c => c.Id == "nbr8800.flexao.x");
        Assert.Equal("ELU2", flexure.Combination);
        Assert.Equal(3, flexure.X);
        Assert.Equal(180 / Nbr8800Flexure.Resistance(Codes(W460), A572, 1.5).Resistance, flexure.Utilization, 9);
        var shear = r.Checks.Single(c => c.Id == "nbr8800.cortante.alma");
        Assert.Equal(120 / Nbr8800Flexure.Shear(Codes(W460), A572).Resistance, shear.Utilization, 9);
        Assert.DoesNotContain(r.Checks, c => c.Id is "nbr8800.compressao" or "nbr8800.tracao" or "nbr8800.interacao");
        Assert.Equal(flexure, r.Governing);
        Assert.Equal(CheckStatus.Ok, r.Status);
    }

    /// <summary>
    /// Flecha da viga biapoiada com carga uniforme de serviço q = 15 kN/m: δ = 5·q·L⁴/(384·E·I) (solução fechada, Martha,
    /// Análise de Estruturas, 2. ed., 2017), contra L/350 = 6/350 m. Só as combinações de serviço entram.
    /// </summary>
    [Fact]
    public void Flecha_total_das_combinacoes_de_servico()
    {
        var delta = 5 * 15 * Math.Pow(6, 4) / (384 * 200e6 * W460.Properties.Ix);
        var (model, _) = Beam(W460, new MemberDesign { Role = MemberRole.Beam, Deflection = new() { Total = new(Ratio: 350) } });
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 60, 0, 0, 0), new(3, 0, 0, 0, 0, 90, 0)] },
            new DesignCombination("ELU", true), new DesignCombination("ELS", false))
        { Deflections = c => c == "ELS" ? -delta : 10 * delta };

        var check = new SteelMemberDesigner().Check(model, forces).Single().Checks.Single(c => c.Id == "nbr8800.flecha.total");

        Assert.Equal("ELS", check.Combination);
        Assert.Equal(delta / (6.0 / 350), check.Utilization, 9);

        // Sem limite na barra nem grupo, não há verificação de flecha.
        var (free, _) = Beam(W460);
        Assert.DoesNotContain(new SteelMemberDesigner().Check(free, forces).Single().Checks, c => c.Id == "nbr8800.flecha.total");
    }

    /// <summary>
    /// Viga de rolamento (NBR 8800:2024, Tabela B.1): com o limite horizontal no critério, a flecha vertical (eixo local z)
    /// vai contra o limite total, L/600, e a horizontal (eixo local y) contra L/400. Sem o limite horizontal, fica só a total.
    /// </summary>
    [Fact]
    public void Viga_de_rolamento_separa_flecha_vertical_e_horizontal()
    {
        var (model, _) = Beam(W460, new MemberDesign { Role = MemberRole.Beam, Deflection = new() { Total = new(Ratio: 600) } });
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 60, 0, 0, 0), new(3, 0, 0, 0, 0, 90, 0)] },
            new DesignCombination("ELU", true), new DesignCombination("ELS", false))
        { Deflections = _ => 0.0184, Local = _ => (0.009, 0.016) };

        var plain = new SteelMemberDesigner().Check(model, forces).Single().Checks;
        Assert.Equal(0.0184 / 0.01, plain.Single(c => c.Id == "nbr8800.flecha.total").Utilization, 9);
        Assert.DoesNotContain(plain, c => c.Id == "nbr8800.flecha.horizontal");

        var runway = new StructuralModel();
        runway.AddMember(new Member(1, runway.AddNode(1, 0, 0, 0), runway.AddNode(2, 6, 0, 0), W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new() { Total = new(Ratio: 600) } },
            Criterion = new CriterionLink("rolamento") { Options = new Dictionary<string, string> { [DeflectionKeys.HorizontalRatio] = "400" } },
        });
        var split = new SteelMemberDesigner().Check(runway, forces).Single().Checks;
        Assert.Equal(0.009 / 0.01, split.Single(c => c.Id == "nbr8800.flecha.total").Utilization, 9);
        Assert.Equal(0.016 / 0.015, split.Single(c => c.Id == "nbr8800.flecha.horizontal").Utilization, 9);
    }

    /// <summary>
    /// Viga de rolamento: a força transversal da ponte age no topo do trilho e o modelo não tem essa torção, então a mesa
    /// superior leva sozinha o momento em y (Fisher, AISC Steel Design Guide 7, 2. ed., vigas de rolamento). Mesa compacta:
    /// M_y,Rd = (b_f²·t_f/4)·f_y/γ_a1 (NBR 8800:2024, 5.4.2 e Anexo G, M_pl = Z·f_y). Sem o limite horizontal no critério,
    /// vale a seção inteira.
    /// </summary>
    [Fact]
    public void Viga_de_rolamento_leva_o_momento_em_y_so_na_mesa_superior()
    {
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 0, 0, 0, 0), new(3, 0, 0, 0, 0, 0, 12)] }, new DesignCombination("ELU", true));
        StructuralModel Model(Dictionary<string, string>? options)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
            {
                Design = new MemberDesign { Role = MemberRole.Beam },
                Criterion = options is null ? null : new CriterionLink("rolamento") { Options = options },
            });
            return model;
        }
        var i = (Reacao.Catalogs.Sections.ISection)W460.Section;
        var flange = i.Bf * i.Bf * i.Tf / 4 * 345_000 / 1.10;
        var runway = new SteelMemberDesigner().Check(Model(new() { [DeflectionKeys.HorizontalRatio] = "500" }), forces).Single().Checks.Single(c => c.Id == "nbr8800.flexao.y");
        Assert.Equal(12 / flange, runway.Utilization, 6);
        var plain = new SteelMemberDesigner().Check(Model(null), forces).Single().Checks.Single(c => c.Id == "nbr8800.flexao.y");
        Assert.True(plain.Utilization < 0.6 * runway.Utilization, $"{plain.Utilization:0.000} contra {runway.Utilization:0.000}");
    }

    /// <summary>
    /// Fadiga da viga de rolamento (NBR 8800:2024, Anexo H): duas posições da ponte num grupo alternativo, uma com
    /// M = +90 kN·m e outra com −30 kN·m. Faixa no canto: Δσ = (90 + 30)/W_x (H.6.3, com inversão de sinal); categoria C
    /// com N = 2·10⁶, σ_SR = (329·44·10⁸/N)^0,333 MPa (H.8-a, Tabela H.1).
    /// </summary>
    [Fact]
    public void Viga_de_rolamento_verifica_a_fadiga_pelas_posicoes_da_ponte()
    {
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
            Criterion = new CriterionLink("rolamento")
            {
                Options = new Dictionary<string, string> { [FatigueKeys.Category] = "C", [FatigueKeys.Cycles] = "2e6", [FatigueKeys.LoadGroups] = "Ponte" },
            },
        });
        var (p1, p2) = (model.AddLoadCase(new LoadCase("P1")), model.AddLoadCase(new LoadCase("P2")));
        model.AddLoadGroup("Ponte", LoadGroupRelation.Alternative, p1, p2);
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 60, 0, 0, 0), new(3, 0, 0, 0, 0, 90, 0)] }, new DesignCombination("ELU", true))
        {
            CaseAt = (c, x) => new SectionForces(x, 0, 0, 0, 0, c == "P1" ? 90 : -30, 0),
        };

        var r = new SteelMemberDesigner().Check(model, forces).Single();

        var range = 120 / W460.Properties.Wx;
        var allowable = Math.Max(Math.Pow(329 * 44e8 / 2e6, 0.333), 69) * 1000;
        Assert.Equal(range / allowable, r.Checks.Single(c => c.Id == "nbr8800.fadiga").Utilization, 9);
        Assert.DoesNotContain(r.Notes, n => n.Id == "FADIGA_NAO_VERIFICADA");

        // H.6.2: a tensão máxima com a ação permanente somada, (300 + 90)/W_x, não passa de 0,66·f_y.
        model.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent });
        var heavy = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 60, 0, 0, 0), new(3, 0, 0, 0, 0, 90, 0)] }, new DesignCombination("ELU", true))
        {
            CaseAt = (c, x) => new SectionForces(x, 0, 0, 0, 0, c switch { "G" => 300, "P1" => 90, _ => -30 }, 0),
        };
        var limited = new SteelMemberDesigner().Check(model, heavy).Single().Checks.Single(c => c.Id == "nbr8800.fadiga");
        Assert.Equal(390 / W460.Properties.Wx / (0.66 * SteelGrades.A572Grade50.Fy), limited.Utilization, 9);
        Assert.Contains("H.6.2", limited.Trail.Comment);

        // Sem as chaves, a barra carregada pelas posições da ponte fica com a fadiga pendente (não sai "atende" limpo).
        var bare = new StructuralModel();
        var beam = bare.AddMember(new Member(1, bare.AddNode(1, 0, 0, 0), bare.AddNode(2, 6, 0, 0), W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
        });
        var wheel = bare.AddLoadCase(new LoadCase("P1"));
        wheel.Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -100, 3));
        bare.AddLoadGroup("Ponte", LoadGroupRelation.Alternative, wheel, bare.AddLoadCase(new LoadCase("P2")));
        var pending = new SteelMemberDesigner().Check(bare, forces).Single();
        Assert.Contains(pending.Pending(), n => n.Id == "FADIGA_PONTE_NAO_VERIFICADA");
        Assert.DoesNotContain(pending.Checks, c => c.Id == "nbr8800.fadiga");

        // Com a categoria e os ciclos, como a tela grava, entram sozinhas as posições da ponte que carregam a barra.
        bare.ReplaceMember(new Member(1, beam.Start, beam.End, beam.Section, beam.Material)
        {
            Design = beam.Design, Criterion = new CriterionLink("rolamento") { Options = new Dictionary<string, string> { [FatigueKeys.Category] = "C", [FatigueKeys.Cycles] = "2000000" } },
        });
        var byScreen = new SteelMemberDesigner().Check(bare, forces).Single();
        Assert.Equal(range / allowable, byScreen.Checks.Single(c => c.Id == "nbr8800.fadiga").Utilization, 9);
        Assert.DoesNotContain(byScreen.Notes, n => n.Id == "FADIGA_PONTE_NAO_VERIFICADA");
    }

    /// <summary>
    /// Furo na alma (formato 47) da viga biapoiada de 6 m com carga uniforme: a dispensa da NBR 8800:2024, F.3, a conta fora dela
    /// (Veríssimo, 1996; os números estão em WebOpeningBeamTests) e a pendência fora do alcance da conta.
    /// </summary>
    [Fact]
    public void Web_openings_are_exempt_checked_or_pending()
    {
        const double Q = 30.0, L = 6.0;
        var model = new StructuralModel();
        var beam = model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, L, 0, 0), W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new LateralBuckling { Top = new FlangeBracing { UnbracedLength = 0 }, Bottom = new FlangeBracing { UnbracedLength = 0 } } },
        });
        static SectionForces Uniform(double x) => new(x, 0, 0, Q * (L / 2 - x), 0, Q * x * (L - x) / 2, 0);
        // A mesma viga com 60 kN a x = 4 m.
        static SectionForces Point(double x) => Uniform(x) with { Vz = Uniform(x).Vz + (x < 4 ? 20 : -40), My = Uniform(x).My + (x < 4 ? 20 * x : 40 * (L - x)) };
        MemberCheckResult Run(Func<double, SectionForces> at, params MemberWebOpening[] holes)
        {
            model.ReplaceMember(beam.WithWebOpenings(holes));
            var line = Enumerable.Range(0, 13).Select(i => at(i * L / 12)).ToArray();
            return new SteelMemberDesigner().Check(model, new Forces(new() { [(1, "ELU")] = line }, new DesignCombination("ELU", true)) { At = (_, x) => at(x) }).Single();
        }

        static bool Pending(MemberCheckResult r, string why) => r.Pending().Any(n => n.Id == PendingChecks.WebOpeningsNote && n.Message.Contains(why, StringComparison.Ordinal));
        static MemberCheck Hole(MemberCheckResult r) => Assert.Single(r.Checks, c => c.Id == "FURO.nbr8800");
        Assert.DoesNotContain(Run(Uniform).Checks, c => c.Id.StartsWith("FURO", StringComparison.Ordinal));

        var small = new MemberWebOpening(3, 0, 0.15, 0.15, WebOpeningShape.Circle);
        var exempt = Run(Uniform, small);
        Assert.Equal("F.3", Hole(exempt).Reference.Item);
        Assert.DoesNotContain(exempt.Notes, n => n.Id == PendingChecks.WebOpeningsNote);
        // Fora dos quartos centrais e com a carga concentrada longe, conta; com a carga a 20 cm, pendência.
        Assert.NotEqual("F.3", Hole(Run(Uniform, small with { Position = 1 })).Reference.Item);
        Assert.NotEqual("F.3", Hole(Run(Point, small)).Reference.Item);
        Assert.True(Pending(Run(Point, small with { Position = 3.8 }), "carga concentrada"));

        // Retangular: os esforços da seção do furo entram na conta; canto vivo pede o raio mínimo.
        var box = new MemberWebOpening(1, 0, 0.4, 0.2, WebOpeningShape.Rectangle);
        var checkedBox = Run(Uniform, box);
        var check = Hole(checkedBox);
        Assert.Equal((75.0, 60.0), (Math.Round(check.Forces!.My, 6), Math.Round(check.Forces.Vz, 6)));
        Assert.Contains(checkedBox.Notes, n => n.Id == "FURO_RAIO_DOS_CANTOS");
        Assert.True(Hole(Run(Uniform, box with { Width = 0.5 })).Utilization > check.Utilization);

        Assert.True(Pending(Run(Uniform, box with { Height = 0.35 }), "0,7·d"));
        Assert.True(Pending(Run(Uniform, box with { Position = 0.5 }), "ponta da peça"));
        Assert.True(Pending(Run(Uniform, box, box with { Position = 1.5 }), "perto demais"));
    }

    /// <summary>
    /// Furo na alma da viga mista (Veríssimo, 1996; os números estão em WebOpeningBeamTests): a laje ajuda no momento positivo, a
    /// viga não escorada confere também o perfil sozinho na concretagem, e sobre momento negativo vale só o aço.
    /// </summary>
    [Fact]
    public void Web_opening_in_a_composite_beam_uses_the_slab()
    {
        const double Q = 30.0, L = 6.0;
        MemberCheckResult Run(bool composite, bool shored, double end, MemberWebOpening hole)
        {
            SectionForces At(double x) => new(x, 0, 0, Q * (L / 2 - x), 0, Q * x * (L - x) / 2 - end, 0);
            Dictionary<string, string> options = composite ? new()
            {
                [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.Fck] = "25", [CompositeBeamKeys.BeamSpacing] = "2.5",
                [CompositeBeamKeys.StudCount] = "15", [CompositeBeamKeys.StudDiameter] = "0.019", [CompositeBeamKeys.Shored] = shored ? "true" : "false",
            } : [];
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, L, 0, 0), W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
            {
                Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new LateralBuckling { Top = new FlangeBracing { UnbracedLength = 0 }, Bottom = new FlangeBracing { UnbracedLength = 0 } } },
                Criterion = new CriterionLink("viga de piso") { Options = options },
                WebOpenings = [hole],
            });
            return new SteelMemberDesigner().Check(model, new Forces(new() { [(1, "ELU")] = Enumerable.Range(0, 13).Select(i => At(i * L / 12)).ToArray() }, new DesignCombination("ELU", true)) { At = (_, x) => At(x) }).Single();
        }

        static MemberCheck Hole(MemberCheckResult r) => Assert.Single(r.Checks, c => c.Id == "FURO.nbr8800");
        static double Of(MemberCheck c, string name) => c.Trail!.Symbols.Single(s => s.Name == name).Value;
        var box = new MemberWebOpening(1.5, 0, 0.5, 0.25, WebOpeningShape.Rectangle, 0.016);
        var steel = Hole(Run(false, true, 0, box));
        var shored = Run(true, true, 0, box);
        var mixed = Hole(shored);
        Assert.True(mixed.Utilization < steel.Utilization);
        Assert.True(Of(mixed, "M_Rd") > Of(steel, "M_Rd") && Of(mixed, "V_Rd") > Of(steel, "V_Rd"));
        // 15 conectores em 3 m: 8 até a borda de maior momento, em x = 1,75 m.
        Assert.Equal(8, Of(mixed, "n"));
        Assert.Contains(shored.Notes, n => n.Id == "FURO_VIGA_MISTA_LAJE");
        Assert.DoesNotContain(shored.Notes, n => n.Id == PendingChecks.WebOpeningsNote);
        Assert.DoesNotContain(shored.Checks, c => c.Id == "FURO.nbr8800.construcao");

        Assert.Single(Run(true, false, 0, box).Checks, c => c.Id == "FURO.nbr8800.construcao");
        // a_o/h_o + 6·h_o/d = 2,13 + 3,67 = 5,8: só com a viga escorada.
        var deep = box with { Width = 0.6, Height = 0.281, Position = 1.5 };
        Assert.DoesNotContain(Run(true, true, 0, deep).Notes, n => n.Id == PendingChecks.WebOpeningsNote);
        Assert.Contains(Run(true, false, 0, deep).Notes, n => n.Id == PendingChecks.WebOpeningsNote && n.Message.Contains("5,6"));
        // Momento negativo sobre a abertura (engaste de 110 kN·m, M = −8,75 em x = 1,5 m): o aço só.
        Assert.DoesNotContain(Hole(Run(true, true, 110, box)).Trail!.Symbols, s => s.Name == "C_h");
    }

    /// <summary>A abertura grande reduz a torção da viga destravada (Veríssimo, 1996, eq. 5-21) e a flexão com o J menor fica pior que a da seção cheia.</summary>
    [Fact]
    public void Large_opening_reduces_the_torsion_constant()
    {
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam }, WebOpenings = [new MemberWebOpening(1.5, 0, 0.6, 0.3, WebOpeningShape.Rectangle, 0.016)],
        });
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 0, 0, 20, 0), new(3, 0, 0, 0, 0, 20, 0)] }, new DesignCombination("ELU", true));
        var r = new SteelMemberDesigner().Check(model, forces).Single();
        Assert.True(r.Checks.Single(c => c.Id == "FURO.nbr8800.flt").Utilization > r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization);
    }

    /// <summary>
    /// Viga biapoiada de 6 m com carga uniforme e sem travamento intermediário: M(x) = q·x·(L − x)/2, com M_A = M_C =
    /// 0,75·M_max e M_B = M_max nos quartos do vão, e Cb = 12,5/(2,5 + 3·0,75 + 4 + 3·0,75) = 12,5/11 (5.4.2.3).
    /// </summary>
    [Fact]
    public void Cb_sai_do_diagrama_do_trecho_destravado()
    {
        const double q = 40, l = 6;
        static SectionForces At(double x) => new(x, 0, 0, q * (l / 2 - x), 0, q * x * (l - x) / 2, 0);
        var (model, _) = Beam(W460, new MemberDesign { Role = MemberRole.Beam });
        var forces = new Forces(new() { [(1, "ELU")] = [At(0), At(3), At(6)] }, new DesignCombination("ELU", true)) { At = (_, x) => At(x) };

        var flexure = new SteelMemberDesigner().Check(model, forces).Single().Checks.Single(c => c.Id == "nbr8800.flexao.x");

        Assert.Equal(180 / Nbr8800Flexure.Resistance(Codes(W460), A572, 6, 12.5 / 11).Resistance, flexure.Utilization, 9);

        // Travada no meio do vão: trecho de 3 m com M_A, M_B e M_C = 78,75, 135 e 168,75 kN·m e M_max = 180 kN·m,
        // Cb = 12,5·180/(2,5·180 + 3·78,75 + 4·135 + 3·168,75) = 2250/1732,5.
        var braced = new FlangeBracing { BracePositions = [3.0] };
        var (bracedModel, _) = Beam(W460, new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = braced, Bottom = braced } });
        var half = new SteelMemberDesigner().Check(bracedModel, forces).Single().Checks.Single(c => c.Id == "nbr8800.flexao.x");
        Assert.Equal(180 / Nbr8800Flexure.Resistance(Codes(W460), A572, 3, 2250 / 1732.5).Resistance, half.Utilization, 9);

        // Sem esforços nos pontos do trecho, Cb = 1.
        var plain = new Forces(new() { [(1, "ELU")] = [At(0), At(3), At(6)] }, new DesignCombination("ELU", true));
        var conservative = new SteelMemberDesigner().Check(model, plain).Single().Checks.Single(c => c.Id == "nbr8800.flexao.x");
        Assert.Equal(180 / Nbr8800Flexure.Resistance(Codes(W460), A572, 6, 1.0).Resistance, conservative.Utilization, 9);
        Assert.True(conservative.Utilization >= flexure.Utilization);
    }

    [Fact]
    public void Pilar_com_compressao_e_momento_verifica_a_interacao()
    {
        var (model, _) = Beam(W460, new MemberDesign { Role = MemberRole.Column });
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, -300, 0, 0, 0, 0, 0), new(6, -300, 0, 25, 0, 150, 10)] }, new DesignCombination("ELU", true));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));

        var nc = Nbr8800Compression.Resistance(
            new CompressionSection(W460.Properties.Area, W460.Properties.Ix, W460.Properties.Iy, W460.Properties.J, Codes(W460).Cw)
            {
                Elements = [new PlateElement("mesa", 0.152 / 2, 0.0108, PlateGroup.AL4, 4), new PlateElement("alma", Codes(W460).H, 0.0076, PlateGroup.AA2)],
            },
            new UnbracedLengths(6, 6, 6), A572).Resistance;
        Assert.Equal(300 / nc, r.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 9);
        var mx = Nbr8800Flexure.Resistance(Codes(W460), A572, 6).Resistance;
        var my = Nbr8800FlexureShapes.MinorAxis(Codes(W460), A572).Resistance;
        var expected = Nbr8800Combined.Interaction(-300, nc, 150, mx, 10, my).Value;
        var interaction = r.Checks.Single(c => c.Id == "nbr8800.interacao");
        Assert.Equal(expected, interaction.Utilization, 9);
        Assert.Equal(6, interaction.X);
        Assert.Contains(r.Checks, c => c.Id == "nbr8800.esbeltez");
    }

    [Fact]
    public void Barras_fora_do_alcance_voltam_nao_verificadas_com_motivo()
    {
        var forces = new Forces(new(), new DesignCombination("ELU", true));
        var excluded = Assert.Single(new SteelMemberDesigner().Check(Beam(W460, new MemberDesign { ExcludeFromDesign = true }).Model, forces));
        Assert.Equal(CheckStatus.NotChecked, excluded.Status);
        Assert.Equal("FORA_DO_DIMENSIONAMENTO", excluded.Notes.Single().Id);

        var concrete = Assert.Single(new SteelMemberDesigner().Check(Beam(W460, material: new Material("C30", 30e6) { Kind = MaterialKind.CastInPlaceConcrete }).Model, forces));
        Assert.Equal("MATERIAL_NAO_ACO", concrete.Notes.Single().Id);

        // Material sem tipo (arquivo antigo, exemplo do galpão): o nome do catálogo de aços basta; outro nome continua recusado.
        var untyped = new SteelMemberDesigner().Check(Beam(W460, material: SteelGrades.A572Grade50.ToCoreMaterial() with { Kind = MaterialKind.Unspecified }).Model, forces);
        Assert.DoesNotContain(untyped.Single().Notes, n => n.Id == "MATERIAL_NAO_ACO");
        var unknown = new SteelMemberDesigner().Check(Beam(W460, material: new Material("Liga X", 200e6)).Model, forces);
        Assert.Equal("MATERIAL_NAO_ACO", unknown.Single().Notes.Single().Id);


        // Critério do tipo de barra (formato 14): a barra sem ajuste próprio herda "fora do dimensionamento".
        var (withCriterion, member) = Beam(W460);
        withCriterion.SetDesignCriterion(new DesignCriterion("Fora", MaterialKind.Steel, new MemberDesign { ExcludeFromDesign = true }));
        var linked = new Member(2, member.Start, member.End, member.Section, member.Material) { Criterion = new CriterionLink("Fora") };
        withCriterion.AddMember(linked);
        Assert.Equal("FORA_DO_DIMENSIONAMENTO", new SteelMemberDesigner().Check(withCriterion, forces, [2]).Single().Notes.Single().Id);

        var noForces = Assert.Single(new SteelMemberDesigner().Check(Beam(W460).Model, forces));
        Assert.Equal("SEM_ESFORCOS", noForces.Notes.Single().Id);

        // Tirante desligado na compressão: as seções existem, mas todos os esforços são nulos.
        var slack = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 0, 0, 0, 0), new(6, 0, 0, 0, 0, 0, 0)] }, new DesignCombination("ELU", true));
        var brace = Assert.Single(new SteelMemberDesigner().Check(Beam(W460).Model, slack));
        Assert.Equal("SEM_ESFORCOS", brace.Notes.Single().Id);
        Assert.Empty(brace.Checks);
    }

    /// <summary>
    /// Contenção lateral (NBR 8800:2024, 4.12; Pfeil, Estruturas de Aço, 8ª ed., 7.5.2, eq. 7.21): pilar de 6 m em duas barras
    /// de 3 m com 1.000 kN, travado no meio por um tirante de 16 mm: F_br = 0,01·1.000 = 10 kN e S_br = 2·(4 − 2/1)·1,35·1.000/3
    /// = 1.800 kN/m. Com M = 100 kN·m no nó, mais 0,02·100/h_o (4.12.3.3). A força não se soma às ações do tirante (4.12.1.1).
    /// </summary>
    [Fact]
    public void Barra_que_trava_o_pilar_recebe_um_por_cento_da_compressao()
    {
        static (StructuralModel, Forces) Case(double moment, MemberDesign? design = null, double rodForce = 0, double turn = 0)
        {
            var model = new StructuralModel();
            var (steel, column) = (SteelGrades.A572Grade50.ToCoreMaterial(), W460.ToCoreSection());
            var (a, mid, top) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), model.AddNode(3, 0, 0, 6));
            var first = model.AddMember(new Member(1, a, mid, column, steel) { Design = design });
            model.AddMember(new Member(2, mid, top, column, steel) { Design = design });
            // Tirante no y local do pilar (fora do plano da alma).
            var axes = first.LocalAxes();
            var away = model.AddNode(4, 4 * axes[1, 0], 4 * axes[1, 1], 3 + turn);
            var rod = ProfileCatalogs.All.SelectMany(c => c.Families).First(q => q.Shape == ProfileShape.RoundBar).Profiles.MinBy(q => Math.Abs(q.Properties.Area - Math.PI * 0.016 * 0.016 / 4))!;
            model.AddMember(new Member(3, mid, away, rod.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial()) { AxialLimit = AxialLimit.TensionOnly });
            SectionForces[] Column() => [new(0, -1000, 0, 0, 0, moment, 0), new(3, -1000, 0, 0, 0, moment, 0)];
            return (model, new Forces(new() { [(1, "ELU")] = Column(), [(2, "ELU")] = Column(), [(3, "ELU")] = [new(0, rodForce, 0, 0, 0, 0, 0), new(4, rodForce, 0, 0, 0, 0, 0)] }, new DesignCombination("ELU", true)));
        }

        static MemberCheckResult Rod((StructuralModel Model, Forces Forces) c) => new SteelMemberDesigner().Check(c.Model, c.Forces, [3]).Single();
        static MemberCheck Brace(MemberCheckResult r) => r.Checks.Single(c => c.Id == "nbr8800.contencao");

        // Sem esforço nenhum o tirante segue não verificado: pode faltar a direção de vento que o traciona.
        Assert.Equal("SEM_ESFORCOS", Assert.Single(Rod(Case(0)).Notes).Id);
        Assert.Empty(Rod(Case(0)).Checks);

        var idle = Rod(Case(0, rodForce: 1));
        Assert.Equal(10, Brace(idle).Trail.Value, 9);
        Assert.Equal(1800, Brace(idle).Trail.Find("nbr8800.contencao.rigidez")!.Symbols.Single().Value, 9);

        // Não se soma: com 30 kN no tirante a tração muda e a contenção não.
        var loaded = Rod(Case(0, rodForce: 30));
        Assert.Equal(Brace(idle).Utilization, Brace(loaded).Utilization, 12);
        Assert.Equal(3, loaded.Checks.Where(c => c.Id.StartsWith("nbr8800.tracao", StringComparison.Ordinal)).Max(c => c.Utilization) / Brace(loaded).Utilization, 6);

        var i = (Reacao.Catalogs.Sections.ISection)W460.Section;
        Assert.Equal(10 + 0.02 * 100 / (i.D - i.Tf), Brace(Rod(Case(100, null, 1))).Trail.Value, 9);

        // Quem calcula o pilar com os 6 m inteiros não conta com a contenção; barra inclinada também fica fora.
        var whole = new MemberDesign { BucklingZ = BucklingAxis.WithLength(6), LateralBuckling = new LateralBuckling { Top = new() { UnbracedLength = 6 }, Bottom = new() { UnbracedLength = 6 } } };
        Assert.DoesNotContain(Rod(Case(100, whole, 30)).Checks, c => c.Id == "nbr8800.contencao");
        Assert.DoesNotContain(Rod(Case(100, null, 30, 5)).Checks, c => c.Id == "nbr8800.contencao");
        // O pilar não é contenção de ninguém.
        var (m, f) = Case(100);
        Assert.DoesNotContain(new SteelMemberDesigner().Check(m, f, [1]).Single().Checks, c => c.Id == "nbr8800.contencao");
    }

    /// <summary>
    /// Viga com pouca compressão e a mesa superior travada a cada 2 m (laje ou correntes), sem K·L do eixo fraco
    /// informado: a esbeltez (NBR 8800:2024, 5.3.4.1) e a compressão usam o trecho entre travamentos, 2 m, no eixo fraco
    /// (decisão do João, 22/12/2026). Com K·L informado, vale o informado. Esbeltez = max(K_xL_x/r_x, K_yL_y/r_y).
    /// </summary>
    [Fact]
    public void Viga_com_mesa_travada_usa_o_trecho_entre_travamentos_no_eixo_fraco()
    {
        var braced = new MemberDesign { LateralBuckling = new() { Top = new() { BracePositions = [2.0, 4.0] } } };
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, -150, 0, 10, 0, 0, 0), new(6, -150, 0, -10, 0, 0, 0)] }, new DesignCombination("ELU", true));
        var p = W460.Properties;

        var r = Assert.Single(new SteelMemberDesigner().Check(Beam(W460, braced).Model, forces));

        Assert.Equal(Math.Max(6 / p.Rx, 2 / p.Ry) / 200, r.Checks.Single(c => c.Id == "nbr8800.esbeltez").Utilization, 6);
        Assert.Equal(2, BucklingLengths.WeakAxis(braced, 6));
        Assert.Equal(6, BucklingLengths.WeakAxis(new MemberDesign(), 6));
        Assert.Equal(3, BucklingLengths.WeakAxis(braced with { BucklingZ = new BucklingAxis { Factor = 0.5 } }, 6));
    }

    /// <summary>
    /// Tirante só de tração (AxialLimit.TensionOnly): a compressão pequena do par de contraventamento frouxo, mantido
    /// com metade da rigidez (ADR 00191), não é esforço de projeto. Só a tração é verificada, com a nota TIRANTE_SO_TRACAO;
    /// a mesma barra sem o limite verifica a compressão.
    /// </summary>
    [Fact]
    public void Tirante_so_de_tracao_ignora_a_compressao_do_par_frouxo()
    {
        MemberCheckResult Run(AxialLimit limit)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), W460.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) { AxialLimit = limit });
            var forces = new Forces(new()
            {
                [(1, "ELU1")] = [new(0, 50, 0, 0, 0, 0, 0), new(6, 50, 0, 0, 0, 0, 0)],
                [(1, "ELU2")] = [new(0, -2.3, 0, 0, 0, 0, 0), new(6, -2.3, 0, 0, 0, 0, 0)],
            }, new DesignCombination("ELU1", true), new DesignCombination("ELU2", true));
            return Assert.Single(new SteelMemberDesigner().Check(model, forces));
        }

        var tie = Run(AxialLimit.TensionOnly);
        Assert.DoesNotContain(tie.Checks, c => c.Id == "nbr8800.compressao");
        Assert.Contains(tie.Checks, c => c.Id == "nbr8800.tracao");
        Assert.Contains(tie.Notes, n => n.Id == "TIRANTE_SO_TRACAO");
        Assert.Contains(Run(AxialLimit.None).Checks, c => c.Id == "nbr8800.compressao");
    }

    /// <summary>
    /// Travamento só da mesa superior (correntes da terça): na FLT (5.4.2 e Anexo D) os trechos da mesa de cima valem
    /// para M_y &gt; 0, que comprime essa mesa, e os da mesa de baixo para M_y &lt; 0. Com M_y &gt; 0 o resultado é o da viga
    /// travada nas duas mesas; com M_y &lt; 0, o da viga sem travamento.
    /// </summary>
    [Fact]
    public void Flt_usa_os_trechos_da_mesa_comprimida()
    {
        FlangeBracing Braced() => new() { BracePositions = [2.0, 4.0] };
        double U(LateralBuckling lt, double moment)
        {
            var (model, _) = Beam(W460, new MemberDesign { LateralBuckling = lt });
            var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 0, 0, moment, 0), new(3, 0, 0, 0, 0, moment, 0), new(6, 0, 0, 0, 0, moment, 0)] }, new DesignCombination("ELU", true));
            return Assert.Single(new SteelMemberDesigner().Check(model, forces)).Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization;
        }

        var topOnly = new LateralBuckling { Top = Braced() };
        Assert.Equal(U(new LateralBuckling { Top = Braced(), Bottom = Braced() }, 200), U(topOnly, 200), 9);
        Assert.Equal(U(new LateralBuckling(), -200), U(topOnly, -200), 9);
        Assert.True(U(topOnly, -200) > U(topOnly, 200));
    }

    /// <summary>
    /// Aço do usuário (formato 37, ADR 0261): fora do catálogo, o f_y e o f_u do material valem; com nome do catálogo,
    /// o f_y digitado vale sobre o do catálogo. Tração no escoamento da seção bruta, N_t,Rd = A_g·f_y/1,10 (NBR 8800:2024, 5.2.2).
    /// </summary>
    [Fact]
    public void Aco_do_usuario_usa_o_f_y_do_material()
    {
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 100, 0, 0, 0, 0, 0), new(6, 100, 0, 0, 0, 0, 0)] }, new DesignCombination("ELU", true));
        double Tension(Material material)
        {
            var (model, _) = Beam(W460, material: material);
            var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));
            Assert.DoesNotContain(r.Notes, n => n.Id == "ACO_SEM_FY");
            return r.Checks.Single(c => c.Id == "nbr8800.tracao").Utilization;
        }

        var own = new Material("Aço da obra", 200e6, 77, 77e6) { Kind = MaterialKind.Steel, Fy = 300e3, Fu = 420e3 };
        Assert.Equal(100 / (W460.Properties.Area * 300e3 / 1.10), Tension(own), 9);
        var typed = SteelGrades.A572Grade50.ToCoreMaterial() with { Fy = 320e3 };
        Assert.Equal(100 / (W460.Properties.Area * 320e3 / 1.10), Tension(typed), 9);

        var (bare, _) = Beam(W460, material: own with { Fy = null, Fu = null });
        Assert.Contains(Assert.Single(new SteelMemberDesigner().Check(bare, forces)).Notes, n => n.Id == "ACO_SEM_FY");
    }

    /// <summary>
    /// Torção das compostas soldadas, contra as fórmulas de parede fina: no I de dois U, ω_n = h_o·b/4 e
    /// σ_w ≤ T·ω_n/(λ·C_w); no caixão de dois I, τ = T/(2·A_m·t) (Bredt; Timoshenko e Goodier, Teoria da Elasticidade,
    /// 3. ed., cap. 10). Com presilhas as peças trabalham separadas e a pendência continua.
    /// </summary>
    [Theory]
    [InlineData("U 152 x 12,2", CompositeArrangement.DoubleI, Reacao.Catalogs.Profiles.CompositeConnection.Welded)]
    [InlineData("U 152 x 12,2", CompositeArrangement.DoubleI, Reacao.Catalogs.Profiles.CompositeConnection.BattenPlates)]
    [InlineData("W 200 x 26,6", CompositeArrangement.DoubleBox, Reacao.Catalogs.Profiles.CompositeConnection.Welded)]
    public void Torcao_das_compostas_pela_secao_montada(string name, CompositeArrangement arrangement, Reacao.Catalogs.Profiles.CompositeConnection connection)
    {
        var piece = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(x => x.Designation == name);
        var data = connection == Reacao.Catalogs.Profiles.CompositeConnection.BattenPlates ? new Dictionary<string, double> { ["BattenSpacing"] = 500, ["BattenHeight"] = 100, ["BattenThickness"] = 8 } : null;
        var built = new CompositeSection(piece, arrangement, connection, CompositeSection.DataFrom(data));
        var section = built.ToCoreSection() with
        {
            Profile = new CatalogReference(ProfileCatalogs.All.First(c => c.Profiles.Contains(piece)).Name, name) { Arrangement = arrangement.ToString(), Connection = connection.ToString(), Data = data },
        };
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), section, SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = 1 }, Bottom = new() { UnbracedLength = 1 } } },
        });
        const double t = 0.5;
        var forces = new Forces(new() { [(1, "ELU")] = [new(0, 0, 0, 0, t, 0, 0), new(6, 0, 0, 0, t, 0, 0)] }, new DesignCombination("ELU", true));
        var r = Assert.Single(new SteelMemberDesigner().Check(model, forces));
        var step = r.Checks.Single(c => c.Id == "nbr8800.torcao").Trail!;
        double Of(string symbol) => step.Symbols.Single(x => x.Name == symbol).Value;
        var separate = connection == Reacao.Catalogs.Profiles.CompositeConnection.BattenPlates;
        Assert.Equal(separate, r.Pending().Any(n => n.Id == PendingChecks.TorsionWarpingUnchecked));
        if (separate)
            return;
        if (arrangement == CompositeArrangement.DoubleBox)
        {
            // Células dos dois I: por simetria o fluxo interno das almas do meio não conta; a célula entre as almas tem A_m = b_f·h_o.
            var i = (Reacao.Catalogs.Sections.ISection)piece.Section;
            Assert.Equal(t / (2 * i.Bf * (i.D - i.Tf) * Math.Min(i.Tf, i.Tw)), Of("τ_Sd"), t / (2 * i.Bf * (i.D - i.Tf) * Math.Min(i.Tf, i.Tw)) * 0.02);
            Assert.Equal(0, Of("σ_Sd"), 9);
            return;
        }

        var u = (Reacao.Catalogs.Sections.TaperedChannelSection)piece.Section;
        var (ho, bf) = (u.D - u.Tf, 2 * u.Bf);
        var (j, cw) = (section.TorsionConstant, u.Tf * Math.Pow(bf, 3) / 12 * ho * ho / 2);
        // A alma dupla soldada pelas costas trabalha com 2·t_w.
        Assert.Equal(t * Math.Max(2 * u.Tw, u.Tf) / j, Of("τ_Sd"), t * 0.02 / j * u.Tw);
        var expected = t * ho * bf / 4 * Math.Sqrt(200e6 / (77e6 * j * cw));
        Assert.Equal(expected, Of("σ_Sd"), 0.05 * expected);
    }
}
