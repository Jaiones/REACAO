using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Codes.Tests;

/// <summary>
/// Anexos normativos da ABNT NBR 6120:2019: materiais de armazenagem (A), pontes rolantes (C) e empoçamento
/// progressivo (D). Valores esperados das próprias tabelas ou de contas à mão com as expressões citadas.
/// </summary>
public class Nbr6120AnnexesTests
{
    private static readonly Nbr6120 Code = Nbr6120.Edition2019;
    private static readonly Nbr6120Annexes Annexes = Code.Rules.Annexes;

    /// <summary>Tabela A.1: 151 materiais, com faixas e ângulos de atrito onde a tabela dá.</summary>
    [Fact]
    public void StoredMaterials()
    {
        Assert.Equal(151, Code.StoredMaterials.Count);
        Assert.Equal(Code.StoredMaterials.Count, Code.StoredMaterials.Select(m => m.Id).Distinct().Count());
        Assert.All(Code.StoredMaterials, m => Assert.True(
            m.Weight > 0 && m.Source.Table == "Tabela A.1" && m.Source.Item == "Anexo A"
            && (m.Minimum ?? m.Weight) <= m.Weight && m.Weight <= (m.Maximum ?? m.Weight)
            && (m.FrictionAngleMinimum ?? m.FrictionAngle ?? 0) <= (m.FrictionAngle ?? 0), m.Id));
        Assert.Equal(5, Code.StoredMaterials.Select(m => m.Class).Distinct().Count());

        var sand = Assert.Single(Code.SearchStoredMaterials("areia umidade natural"));
        Assert.Equal((18.0, 17.0, 19.0, 30.0), (sand.Weight, sand.Minimum!.Value, sand.Maximum!.Value, sand.FrictionAngle!.Value));
        var coke = Assert.Single(Code.SearchStoredMaterials("coque"));
        Assert.Equal((40.0, 35.0, 45.0), (coke.FrictionAngle!.Value, coke.FrictionAngleMinimum!.Value, coke.FrictionAngleMaximum!.Value));
        Assert.Equal(133.0, Assert.Single(Code.SearchStoredMaterials("mercurio")).Weight);
        Assert.Equal(2, Code.SearchStoredMaterials("agua doce").Count);
        Assert.Null(Assert.Single(Code.SearchStoredMaterials("papel em rolos")).FrictionAngle);
    }

    /// <summary>
    /// Pontes rolantes (Anexo C). À mão: peso próprio estimado de ponte de 20 m e 10 t,
    /// (0,25 + 1,5 × 20/100) × 10 = 5,5 t (C.1); força longitudinal com 400 kN de cargas máximas nas rodas,
    /// 0,10 × 400 = 40 kN (C.2).
    /// </summary>
    [Fact]
    public void CraneVerticalAndLongitudinal()
    {
        Assert.Equal(5.5, Annexes.EstimatedCraneSelfWeight(20, 10), 12);
        Assert.Equal(0.25, Annexes.CraneVerticalImpact(CraneOperation.SingleGirder));
        Assert.Equal(0.25, Annexes.CraneVerticalImpact(CraneOperation.Cab));
        Assert.Equal(0.10, Annexes.CraneVerticalImpact(CraneOperation.PendantOrRemote));
        Assert.Equal(0.0, Annexes.CraneVerticalImpact(CraneOperation.Manual));
        Assert.Equal(40.0, Annexes.CraneLongitudinalForce(400), 12);
    }

    /// <summary>
    /// Força transversal por lado (C.2, Tabela C.1), à mão, com carga içada de 100 kN, trole de 20 kN e ponte de 150 kN:
    /// controle pendente, 0,10 × (100 + 20) = 12 kN; cabine em edificação geral, maior de 12, 0,05 × (100 + 150) =
    /// 12,5 e 0,15 × 100 = 15 kN; cabine com caçamba e eletroímã, 0,50 × 100 = 50 kN; estripador com lingote e
    /// lingoteira de 80 kN, 1,00 × 80 = 80 kN.
    /// </summary>
    [Fact]
    public void CraneTransverseForce()
    {
        var pendant = Annexes.CraneTransverseForce(CraneOperation.PendantOrRemote, 100, 20);
        Assert.Equal((12.0, 1), (Math.Round(pendant.Force, 12), pendant.GoverningCase));
        Assert.Single(pendant.Cases);

        var cab = Annexes.CraneTransverseForce(CraneOperation.Cab, 100, 20, 150);
        Assert.Equal(new[] { 12.0, 12.5, 15.0 }, cab.Cases.Select(c => Math.Round(c, 12)));
        Assert.Equal((15.0, 3), (Math.Round(cab.Force, 12), cab.GoverningCase));
        Assert.Equal("Tabela C.1", cab.Source.Table);

        Assert.Equal(50.0, Annexes.CraneTransverseForce(CraneOperation.Cab, 100, 20, 150, "cacamba-eletroima").Force, 12);
        Assert.Equal(80.0, Annexes.CraneTransverseForce(CraneOperation.Cab, 100, 20, 150, "estripador", 80).Force, 12);
        Assert.Equal(6, Annexes.CraneTransversePurposes.Count);
        Assert.Throws<ArgumentException>(() => Annexes.CraneTransverseForce(CraneOperation.Manual, 100, 20));
    }

    /// <summary>Atuação conjunta (C.3, Tabela C.2) e fadiga (C.4).</summary>
    [Fact]
    public void CraneJointActionAndFatigue()
    {
        Assert.Equal((true, 1.0), Pair(Annexes.CraneJointAction(1)));
        Assert.Equal((false, 0.5), Pair(Annexes.CraneJointAction(2)));
        Assert.Equal((false, 0.5), Pair(Annexes.CraneJointAction(3)));
        Assert.Equal((true, 0.5), Pair(Annexes.CraneFatigue));
        Assert.Equal("C.4", Annexes.CraneFatigue.Source.Item);
        Assert.Throws<ArgumentOutOfRangeException>(() => Annexes.CraneJointAction(4));

        static (bool, double) Pair(CraneActionFactors f) => (f.WithVerticalImpact, f.HorizontalFraction);
    }

    /// <summary>
    /// O último termo das equações do Anexo D é a rotação no apoio de viga biapoiada com carga uniforme, w·L³/(24·E·I)
    /// (solução fechada; J. M. Gere, Mecânica dos Materiais, tabela de deflexões de vigas simples). Conferido com o
    /// próprio solver do Reação: viga de 10 m, E = 200·10⁶ kN/m², I = 2·10⁻⁵ m⁴, w = 0,5 kN/m.
    /// </summary>
    [Fact]
    public void PondingRotationMatchesTheSolver()
    {
        const double length = 10, e = 200e6, inertia = 2e-5, w = 0.5;
        var model = StructuralModel.Plane();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, length, 0, 0);
        var beam = model.AddMember(new Member(1, a, b, Section.Plane("terça", 1e-3, inertia), new Material("aço", e)));
        model.AddSupport(new Support(a, new[] { true, false, true, false, false, false }));
        model.AddSupport(Support.RollerZ(b));
        var load = model.AddLoadCase(new LoadCase("g"));
        load.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -w));
        var rotation = Math.Abs(LinearStaticAnalysis.Run(model, load).Displacement(1).Ry);
        Assert.Equal(w * Math.Pow(length, 3) / (24 * e * inertia), rotation, 12);

        // Mesma rotação, em %, é o que o Anexo D desconta da inclinação de projeto.
        var check = Annexes.PondingCheck(designSlope: 3, camber: 0, span: length, deadLoad: w, rainIntensity: 0, elasticModulus: e, inertiaPerWidth: inertia);
        Assert.Equal(3 - 100 * rotation, check.EffectiveSlopeDead, 12);
    }

    /// <summary>
    /// Verificação de empoçamento (Anexo D), à mão: id = 3 %, L = 10 m, g = 0,5 kN/m², p = 150 mm/h, E·I = 4000 kN·m²/m.
    /// Eq. 1: 3 − 100 × 0,5 × 1000/96 000 = 2,4792 % (≥ 1 %). Eq. 2: 3 − 100 × (0,5 + 1,5) × 1000/96 000 = 0,9167 % (&gt; 0).
    /// Com contraflecha de 30 mm: + 0,24 × 30/10 = + 0,72 %. Com treliça: I × 0,85. Com secundário a = 0,02 m a
    /// e = 2 m da borda: − 0,02 × 100/2 = − 1 % (eq. 3).
    /// </summary>
    [Fact]
    public void PondingCheckByHand()
    {
        var check = Annexes.PondingCheck(3, 0, 10, 0.5, 150, 200e6, 2e-5);
        Assert.Equal(3 - 50000.0 / 96000, check.EffectiveSlopeDead, 12);
        Assert.Equal(3 - 200000.0 / 96000, check.EffectiveSlopeDeadAndRain, 12);
        Assert.True(check.Passes);
        Assert.Equal("Anexo D", check.Source.Item);

        Assert.Equal(check.EffectiveSlopeDead + 0.72, Annexes.PondingCheck(3, 30, 10, 0.5, 150, 200e6, 2e-5).EffectiveSlopeDead, 12);
        Assert.Equal(3 - 200000.0 / 81600, Annexes.PondingCheck(3, 0, 10, 0.5, 150, 200e6, 2e-5, truss: true).EffectiveSlopeDeadAndRain, 12);
        Assert.Equal(check.EffectiveSlopeDead - 1.0, Annexes.PondingCheck(3, 0, 10, 0.5, 150, 200e6, 2e-5, false, 0.02, 2).EffectiveSlopeDead, 12);

        // Inclinação de 1,2 %: a equação 1 dá 0,679 %, abaixo do mínimo de 1 %.
        var flat = Annexes.PondingCheck(1.2, 0, 10, 0.5, 150, 200e6, 2e-5);
        Assert.False(flat.Passes);
        Assert.True(flat.EffectiveSlopeDead < 1.0);
    }
}
