using System.Globalization;
using System.Text.RegularExpressions;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Carga no vão de U fora do centro de torção: o cálculo leva a carga pelo eixo, sem o torque, e a barra fica com a pendência
/// CARGA_FORA_DO_CENTRO_DE_TORCAO e o tamanho do efeito. Conta fechada independente para o U 150 x 50 x 4,75 biapoiado de
/// 3 m com carga uniforme na alma e apoios em garfo (Seaburg e Carter, AISC Design Guide 9, 1997: e, C_w e W_n do U de
/// parede fina no apêndice A; bimomento da torção uniforme no apêndice B, caso 3): σ_w/σ_b ≈ 0,43.
/// </summary>
public class ShearCenterLoadTests
{
    private const double L = 3;

    private sealed class Forces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public bool? SecondOrder => false;

        public (double B2, Reacao.Codes.Stability.SwayClass Class)? Displaceability => null;

        public double? Deflection(int memberId, string combination) => null;

        public (double Z, double Y)? DeflectionLocal(int memberId, string combination) => null;

        public SectionForces? CaseForcesAt(int memberId, string loadCase, double x) => null;

        public SectionForces? ForcesAt(int memberId, string combination, double x) => new(x, 0, 0, 0, 0, 0.5 * x * (L - x), 0);

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [.. Enumerable.Range(0, 5).Select(i => ForcesAt(memberId, combination, i * L / 4)!)];
    }

    private static CriteriaIssue? Note(string profile, LoadDirection direction, MemberRole role = MemberRole.Beam, bool restrained = false, bool torque = false)
    {
        var model = new StructuralModel();
        var section = ProfileCatalogs.FindAll(profile).First(p => p.Designation == profile).ToCoreSection();
        var m = model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, L, 0, 0), section, SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = role },
            Criterion = restrained ? new CriterionLink("travada") { Options = new Dictionary<string, string> { [TorsionKeys.Restrained] = "true" } } : null,
        });
        var lc = new LoadCase("Q");
        lc.Add(new MemberUniformLoad(m, direction, -1));
        if (torque)
            lc.Add(new MemberDistributedMoment(m, LoadDirection.LocalX, 0.016, 0.016));
        model.AddLoadCase(lc);
        return new SteelMemberDesigner().Check(model, new Forces(), [1]).Single().Notes.SingleOrDefault(n => n.Id == "CARGA_FORA_DO_CENTRO_DE_TORCAO");
    }

    [Fact]
    public void U_com_carga_na_alma_tem_a_pendencia_com_o_empenamento_da_conta_fechada()
    {
        // Linha média: h = 150 − 4,75, b = 50 − 4,75/2; E = 200 GPa, G = 77 GPa.
        double t = 0.00475, h = 0.150 - t, b = 0.050 - t / 2;
        var e = 3 * b * b / (6 * b + h);
        var cw = t * Math.Pow(b, 3) * h * h * (3 * b + 2 * h) / (12 * (6 * b + h));
        var j = (2 * b + h) * Math.Pow(t, 3) / 3;
        var wn = h / 2 * Math.Max(b - e, e);
        var wx = (t * Math.Pow(h, 3) / 12 + 2 * b * t * h * h / 4) / (h / 2);
        var lambda = Math.Sqrt(77e6 * j / (200e6 * cw));
        var expected = e * (1 - 1 / Math.Cosh(lambda * L / 2)) / (lambda * lambda) * wn / cw / (L * L / 8 / wx);
        Assert.InRange(expected, 0.40, 0.46);

        var note = Note("U 150 x 50 x 4,75", LoadDirection.GlobalZ);
        Assert.NotNull(note);
        var ratio = double.Parse(Regex.Match(note.Message, @"chega a (\d+[.,]\d+) vez").Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        Assert.InRange(ratio / expected, 0.92, 1.08);
        var mm = double.Parse(Regex.Match(note.Message, @"fica a (\d+[.,]?\d*) mm").Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        Assert.InRange(mm / (e * 1000), 0.97, 1.03);
    }

    [Fact]
    public void Sem_pendencia_travada_com_torque_lancado_na_terca_no_eixo_de_simetria_e_no_I()
    {
        Assert.Null(Note("U 150 x 50 x 4,75", LoadDirection.GlobalZ, restrained: true));
        Assert.Null(Note("U 150 x 50 x 4,75", LoadDirection.GlobalZ, torque: true));
        Assert.Null(Note("U 150 x 50 x 4,75", LoadDirection.GlobalZ, MemberRole.Purlin));
        Assert.Null(Note("U 150 x 50 x 4,75", LoadDirection.LocalY)); // em pé, o y local é o eixo de simetria
        Assert.Null(Note("W 150 x 13,0", LoadDirection.GlobalZ));
        Assert.NotNull(Note("Ue 200 x 75 x 20 x 2,00", LoadDirection.GlobalZ));
    }
}
