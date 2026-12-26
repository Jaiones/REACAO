using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Design;
using Reacao.Codes.Timber;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Timber;

/// <summary>
/// Peças compostas e ligações de madeira gravadas no modelo (formato 40) na verificação por barra. A viga colada confere
/// com a seção homogênea da resistência dos materiais (σ = M·y/I, τ = V·Q/(I·b); Timoshenko e Gere, Mecânica dos
/// Sólidos, vol. 1, cap. 5); a coluna e as ligações conferem com as funções da norma chamadas direto, que têm testes
/// próprios (Nbr7190CompositeTests e Nbr7190ConnectionsTests).
/// </summary>
public class TimberModelBuiltUpTests
{
    private sealed class Forces(Func<int, SectionForces[]> stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations(memberId);
    }

    private static Section Rectangle(double b, double h) => new($"{b}x{h}", b * h, b * h * h * h / 12, h * b * b * b / 12, 0.0);

    private static readonly TimberStrengths D30 = Nbr7190.Strengths(TimberClasses.D30, TimberLoadClass.Long, 1, TimberProduct.Solid);

    [Fact]
    public void Viga_T_colada_confere_com_a_secao_homogenea()
    {
        // Mesa 30 × 5 cm sobre alma 5 × 20 cm, colada (γ = 1): y_g a partir do topo, I pela translação de eixos.
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0), Rectangle(0.05, 0.25), TimberClasses.D30.ToCoreMaterial(1)));
        model.TimberBuiltUps = [new MemberTimberBuiltUp(1, TimberBuiltUpKind.Beam, [new(0.30, 0.05), new(0.05, 0.20)], new(TimberFastenerType.Glued, 0, 0))];
        const double m = 6, v = 5;
        var r = Assert.Single(new TimberMemberDesigner().Check(model, new Forces(_ => [new(0, 0, 0, v, 0, 0, 0), new(2, 0, 0, 0, 0, m, 0)])));

        double a1 = 0.30 * 0.05, a2 = 0.05 * 0.20;
        var yg = (a1 * 0.025 + a2 * 0.15) / (a1 + a2);
        var i = 0.30 * Math.Pow(0.05, 3) / 12 + a1 * Math.Pow(yg - 0.025, 2) + 0.05 * Math.Pow(0.20, 3) / 12 + a2 * Math.Pow(0.15 - yg, 2);
        var sigma = m * Math.Max(yg, 0.25 - yg) / i;
        var below = 0.25 - yg;
        var tau = v * (0.05 * below * below / 2) / (i * 0.05);

        Assert.Equal(sigma / D30.Fmd, r.Checks.Single(c => c.Id == "nbr7190.composta.flexao").Utilization, 6);
        Assert.Equal(tau / D30.Fvd, r.Checks.Single(c => c.Id == "nbr7190.composta.cisalhamento").Utilization, 6);
        Assert.Contains(r.Notes, n => n.Id == "MADEIRA_COMPOSTA_VIGA");
    }

    private sealed class Service(SectionForces[] stations, double deflection) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true), new("QP", false)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;

        public double? Deflection(int memberId, string combination) => deflection;
    }

    /// <summary>
    /// Viga de duas tábuas b × h/2 empilhadas: colada, a flecha é a da maciça b × h; com pinos tão frouxos que não ligam nada, a
    /// das duas tábuas soltas, I/4, 4 vezes maior; com pinos comuns, a do método γ com K_ser refeito aqui, entre as duas.
    /// Vigas sorteadas; a torção, que o método não cobre, não pode sair "atende".
    /// </summary>
    [Fact]
    public void Flecha_da_viga_composta_conta_o_escorregamento_dos_pinos()
    {
        foreach (var seed in Enumerable.Range(1, 60))
        {
            var random = new Random(seed);
            double b = 0.05 + 0.01 * random.Next(10), h = 0.16 + 0.02 * random.Next(12), length = 3 + 0.5 * random.Next(7), spacing = 0.05 + 0.01 * random.Next(20);
            var wood = TimberClasses.D30.ToCoreMaterial(TimberClasses.D30.E0Mean / 16);
            double Ratio(TimberFastener fastener, double step, double torsion = 0, CheckStatus? status = null)
            {
                var model = new StructuralModel();
                model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, length, 0, 0), Rectangle(b, h), wood)
                {
                    Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new() { Total = new(Ratio: 300) } },
                });
                model.TimberBuiltUps = [new MemberTimberBuiltUp(1, TimberBuiltUpKind.Beam, [new(b, h / 2), new(b, h / 2)], fastener) { SpacingMin = step }];
                var r = Assert.Single(new TimberMemberDesigner().Check(model, new Service([new(0, 0, 0, 0.1, torsion, 0, 0), new(length / 2, 0, 0, 0, torsion, 0.1, 0)], 1e-3)));
                if (status is { } expected)
                    Assert.Equal(expected, r.Status);
                return r.Checks.Single(c => c.Id == "nbr7190.flecha.final").Trail.Value / (1e-3 * 1.6);
            }

            Assert.Equal(1, Ratio(new(TimberFastenerType.Glued, 0, 0), 0.1), 9);
            Assert.Equal(4, Ratio(new(TimberFastenerType.Bolt, 1e-9, 400e3), 0.1), 3);
            var kser = Math.Pow(TimberClasses.D30.Density, 1.5) * 12 / 23; // Tabela 17, pino de 12 mm
            var (e, a) = (TimberClasses.D30.E0Mean, b * h / 2);
            var gamma = 1 / (1 + Math.PI * Math.PI * e * a * spacing / (kser * length * length));
            // Dois elementos iguais com braço h/2 e só o de cima com γ: I = 2·b·(h/2)³/12 + A·(h/2)²·γ/(1 + γ).
            var ef = 2 * b * Math.Pow(h / 2, 3) / 12 + a * h * h / 4 * gamma / (1 + gamma);
            Assert.Equal(b * h * h * h / 12 / ef, Ratio(new(TimberFastenerType.Bolt, 0.012, 400e3), spacing), 6);
            Ratio(new(TimberFastenerType.Bolt, 0.012, 400e3), spacing, torsion: 0.5, status: CheckStatus.NotChecked);
        }
    }

    [Fact]
    public void Coluna_de_pecas_afastadas_usa_a_esbeltez_efetiva()
    {
        // Duas peças 6 × 16 cm afastadas 6 cm, espaçadores pregados interpostos a cada 0,8 m, 3 m de altura.
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), Rectangle(0.12, 0.16), TimberClasses.D30.ToCoreMaterial(1)));
        model.TimberBuiltUps = [new MemberTimberBuiltUp(1, TimberBuiltUpKind.SpacedColumn, [new(0.06, 0.16)], new(TimberFastenerType.Nail, 0.005, 600_000))
            { Pieces = 2, Gap = 0.06, SpacerSpacing = 0.8, Interposed = true }];
        var r = Assert.Single(new TimberMemberDesigner().Check(model, new Forces(_ => [new(0, -50, 0, 0, 0, 0, 0), new(3, -50, 0, 0, 0, 0, 0)])));

        var column = Nbr7190Composite.Spaced(2, 0.06, 0.16, 0.06, 3, 0.8, Nbr7190Composite.Eta(true, "pregado", true), true);
        var slenderness = r.Checks.Single(c => c.Id == "nbr7190.esbeltez");
        Assert.Equal(Math.Max(column.Effective, 3 * Math.Sqrt(12) / 0.16), slenderness.Trail.Value, 9);
        Assert.Equal(50 / (2 * 0.06 * 0.16) / D30.Fc0d, r.Checks.Single(c => c.Id == "nbr7190.compressao").Utilization, 9);
        Assert.Contains(r.Notes, n => n.Id == "MADEIRA_COLUNA_AFASTADA");
    }

    [Fact]
    public void Ligacoes_do_no_entram_na_primeira_barra()
    {
        // Perna a 30° do banzo, ligada por entalhe; banzo emendado a outra barra por 4 parafusos de 12,5 mm em corte duplo.
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 3, 0, 0);
        var n3 = model.AddNode(3, 3 * Math.Cos(Math.PI / 6), 0, 3 * Math.Sin(Math.PI / 6));
        var n4 = model.AddNode(4, -3, 0, 0);
        var mat = TimberClasses.D30.ToCoreMaterial(1);
        model.AddMember(new Member(1, n1, n2, Rectangle(0.06, 0.16), mat));
        model.AddMember(new Member(2, n1, n3, Rectangle(0.06, 0.12), mat));
        model.AddMember(new Member(3, n4, n1, Rectangle(0.06, 0.16), mat));
        model.TimberJoints =
        [
            new TimberJoint(1, 1, [2, 1], TimberJointKind.Notch) { Depth = 0.03, Heel = 0.15 },
            new TimberJoint(2, 1, [3, 1], TimberJointKind.Dowel) { Fastener = new(TimberFastenerType.Bolt, 0.0125, 400_000), Count = 4, ShearPlanes = 2, T1 = 0.06, T2 = 0.06 },
        ];
        var forces = new Forces(id => id switch
        {
            2 => [new(0, -20, 0, 0, 0, 0, 0), new(3, -20, 0, 0, 0, 0, 0)],
            3 => [new(0, 15, 0, 0, 0, 0, 0), new(3, 15, 0, 0, 0, 0, 0)],
            _ => [new(0, 10, 0, 0, 0, 0, 0), new(3, 10, 0, 0, 0, 0, 0)],
        });
        var results = new TimberMemberDesigner().Check(model, forces);

        var (compression, shear) = Nbr7190Connections.Notch(20, Math.PI / 6, 0.06, 0.03, 0.15, D30.Fc0d, D30.Fvd);
        var leg = results.Single(x => x.MemberId == 2);
        Assert.Equal(compression.Verdict!.Utilization, leg.Checks.Single(c => c.Id == "nbr7190.entalhe.compressao").Utilization, 9);
        Assert.Equal(shear.Verdict!.Utilization, leg.Checks.Single(c => c.Id == "nbr7190.entalhe.cisalhamento").Utilization, 9);

        var rhok = Nbr7190Connections.CharacteristicDensity(TimberClasses.D30.Density);
        var fe = Nbr7190Connections.BoltEmbedment(rhok, 0.0125, 0, TimberSpecies.Hardwood);
        var pin = Nbr7190Connections.DoubleShear(fe, fe, 0.06, 0.06, 0.0125, Nbr7190Connections.PinMoment(400_000, 0.0125));
        var joint = Nbr7190Connections.Joint(pin, 2, 4, Nbr7190.Kmod1(TimberLoadClass.Long), Nbr7190.Kmod2(1), 15, 0.0125, 0.06);
        var splice = results.Single(x => x.MemberId == 3);
        Assert.Equal(joint.Verdict!.Utilization, splice.Checks.Single(c => c.Id == "nbr7190.ligacao.pinos").Utilization, 9);
        // Espaçamentos e bordas (NBR 7190-1, 7.1.10, Tabela 14) não verificados: o arquivo não guarda a posição dos pinos.
        Assert.Contains(splice.Notes, n => n.Id == "MADEIRA_LIGACAO_ESPACAMENTOS" && n.Reference!.Item == "7.1.10");
        Assert.Contains(splice.Pending(), n => n.Id == "MADEIRA_LIGACAO_ESPACAMENTOS"); // "atende com pendência"
        Assert.DoesNotContain(results.Single(x => x.MemberId == 1).Checks, c => c.Id.StartsWith("nbr7190.entalhe", StringComparison.Ordinal));
    }

    [Fact]
    public void Furos_e_entalhe_das_ligacoes_saem_da_area()
    {
        // O mesmo nó do teste acima. NBR 7190-1:2022, 6.3.2 e 6.3.3: tensões na área líquida. Banzo 6 × 16 cm:
        // entalhe e·b = 3 × 6 = 18 cm²; 4 parafusos de 12,5 mm (furo d + 1 mm, 7.1.11), a2 = 4d e a4,c = 3d (Tabela 14):
        // cabem ⌊(16 − 6·1,25)/5⌋ + 1 = 2 numa seção, 2 × 1,35 × 6 = 16,2 cm². Vale a pior ponta.
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 3, 0, 0);
        var n3 = model.AddNode(3, 3 * Math.Cos(Math.PI / 6), 0, 3 * Math.Sin(Math.PI / 6));
        var n4 = model.AddNode(4, -3, 0, 0);
        var mat = TimberClasses.D30.ToCoreMaterial(1);
        model.AddMember(new Member(1, n1, n2, Rectangle(0.06, 0.16), mat));
        model.AddMember(new Member(2, n1, n3, Rectangle(0.06, 0.12), mat));
        model.AddMember(new Member(3, n4, n1, Rectangle(0.06, 0.16), mat));
        model.AddMember(new Member(4, n2, n3, Rectangle(0.06, 0.16), mat));
        model.TimberJoints =
        [
            new TimberJoint(1, 1, [2, 1], TimberJointKind.Notch) { Depth = 0.03, Heel = 0.15 },
            new TimberJoint(2, 1, [3, 1], TimberJointKind.Dowel) { Fastener = new(TimberFastenerType.Bolt, 0.0125, 400_000), Count = 4, ShearPlanes = 2, T1 = 0.06, T2 = 0.06 },
        ];
        var forces = new Forces(id => id switch
        {
            2 => [new(0, -20, 0, 0, 0, 0, 0), new(3, -20, 0, 0, 0, 0, 0)],
            _ => [new(0, 10, 0, 0, 0, 0, 0), new(3, 10, 0, 0, 0, 0, 0)],
        });
        var results = new TimberMemberDesigner().Check(model, forces);
        double Tension(int id) => results.Single(x => x.MemberId == id).Checks.Single(c => c.Id == "nbr7190.tracao").Utilization;

        Assert.Equal(10 / (0.0096 - 0.0018) / D30.Ft0d, Tension(1), 9);
        Assert.Equal(10 / (0.0096 - 2 * 0.0135 * 0.06) / D30.Ft0d, Tension(3), 9);
        Assert.Equal(20 / 0.0072 / D30.Fc0d, results.Single(x => x.MemberId == 2).Checks.Single(c => c.Id == "nbr7190.compressao").Utilization, 9);
        Assert.Equal(10 / 0.0096 / D30.Ft0d, Tension(4), 9);
        Assert.Contains(results.Single(x => x.MemberId == 1).Notes, n => n.Id == "MADEIRA_AREA_LIQUIDA");
        Assert.Contains(results.Single(x => x.MemberId == 4).Notes, n => n.Id == "MADEIRA_AREA_BRUTA");

        // Pino sem diâmetro não dá para descontar: pendência.
        model.TimberJoints = [new TimberJoint(2, 1, [3, 1], TimberJointKind.Notch)];
        var pending = new TimberMemberDesigner().Check(model, forces).Single(x => x.MemberId == 1);
        Assert.Contains(pending.Pending(), n => n.Id == "MADEIRA_AREA_LIQUIDA_PENDENTE");
    }
}
