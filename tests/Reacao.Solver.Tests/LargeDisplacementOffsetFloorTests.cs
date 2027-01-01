using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Piso do resíduo em grandes deslocamentos com trecho rígido. O braço do trecho soma cancelamento na força interna, e o
/// resíduo para uns 10 vezes acima do piso da barra sem trecho (ponte OpenSees: pórtico espacial sorteado, semente 7,
/// reduzido ao que precisa, trechos rígidos e cargas nodais de alguns kN; o resíduo parava em 1,6·10⁻⁹ da escala das
/// forças, e um décimo da carga fechava). Carga pequena: o resultado é o de 1ª ordem.
/// </summary>
public class LargeDisplacementOffsetFloorTests
{
    [Fact]
    public void Portico_espacial_com_trechos_rigidos_fecha_na_tolerancia_padrao()
    {
        var model = new StructuralModel();
        var mat = new Material("aço", 200e6, 0, 77e6);
        var s0 = new Section("S0", 0.017822, 5.04699e-05, 7.49435e-06, 5.9779e-05);
        var s1 = new Section("S1", 0.0167206, 7.3974e-05, 6.69617e-05, 3.37934e-05);
        var s2 = new Section("S2", 0.00355272, 4.46258e-05, 8.81494e-05, 4.26794e-05);
        var s3 = new Section("S3", 0.00574905, 7.56438e-05, 9.99055e-05, 9.82008e-05);
        var s4 = new Section("S4", 0.00250423, 0.000329518, 1.48458e-05, 6.29678e-05);
        var s5 = new Section("S5", 0.0176946, 7.24763e-05, 7.62875e-05, 9.25364e-05);
        var s6 = new Section("S6", 0.0161715, 0.000258794, 4.07753e-05, 4.90844e-05);
        var s7 = new Section("S7", 0.0138081, 0.000265371, 5.88036e-05, 9.22505e-05);
        var s8 = new Section("S8", 0.00782087, 0.000118266, 2.97368e-06, 3.74742e-05);
        var s9 = new Section("S9", 0.00215902, 1.4773e-05, 2.72347e-05, 1.8078e-05);
        var s10 = new Section("S10", 0.00934141, 0.000164784, 4.52289e-05, 7.86792e-06);
        var s11 = new Section("S11", 0.00237999, 0.000381445, 8.52168e-05, 6.84009e-05);
        var s12 = new Section("S12", 0.0116542, 0.000322602, 1.52846e-05, 9.51499e-05);
        var s13 = new Section("S13", 0.00443317, 7.82618e-05, 5.69705e-05, 8.73166e-05);
        var s14 = new Section("S14", 0.00587161, 1.79926e-06, 3.41938e-05, 3.0171e-05);
        var s15 = new Section("S15", 0.00514113, 5.53015e-05, 3.08468e-05, 9.20341e-05);
        var s16 = new Section("S16", 0.00224541, 0.000171457, 8.32864e-05, 7.5914e-06);
        var n1 = model.AddNode(1, -0.213707, 0.281871, -0.732122);
        var n2 = model.AddNode(2, 5.72635, 0.549707, 0.567939);
        var n3 = model.AddNode(3, -0.081568, 4.69171, -0.0882936);
        var n4 = model.AddNode(4, 4.37808, 4.61113, -0.156779);
        var n5 = model.AddNode(5, 0.487814, -0.263452, 3.58668);
        var n6 = model.AddNode(6, 4.24004, 0.395203, 3.10465);
        var n7 = model.AddNode(7, -0.5201, 3.96487, 2.81757);
        var n8 = model.AddNode(8, 4.2457, 4.7238, 2.2398);
        var n9 = model.AddNode(9, -0.0315097, 0.349803, 6.43419);
        var n10 = model.AddNode(10, 4.67548, -0.620737, 5.46246);
        var n11 = model.AddNode(11, -0.660883, 3.30613, 6.52614);
        var n12 = model.AddNode(12, 4.44239, 4.06705, 6.69132);
        model.AddMember(new Member(1, n1, n5, s0, mat));
        model.AddMember(new Member(2, n2, n6, s1, mat) { OffsetAtEnd = new(0.189375, 0.0439043, 0.0920324) });
        model.AddMember(new Member(3, n5, n6, s2, mat));
        model.AddMember(new Member(4, n3, n7, s3, mat) { OffsetAtStart = new(0.163522, 0.160819, 0.00615527) });
        model.AddMember(new Member(5, n5, n7, s4, mat) { OffsetAtStart = new(0.05364, 0.13579, -0.129257) });
        model.AddMember(new Member(6, n4, n8, s5, mat));
        model.AddMember(new Member(7, n7, n8, s6, mat) { OffsetAtStart = new(-0.00281493, 0.0865286, -0.072374) });
        model.AddMember(new Member(8, n6, n8, s7, mat) { OffsetAtStart = new(-0.266592, 0.0658173, -0.231372) });
        model.AddMember(new Member(9, n5, n9, s8, mat));
        model.AddMember(new Member(10, n6, n10, s9, mat));
        model.AddMember(new Member(11, n9, n10, s10, mat) { OffsetAtStart = new(-0.183052, -0.20566, -0.232071), OffsetAtEnd = new(0.261031, -0.0843799, -0.0582916) });
        model.AddMember(new Member(12, n5, n10, s11, mat));
        model.AddMember(new Member(13, n7, n11, s12, mat));
        model.AddMember(new Member(14, n9, n11, s13, mat));
        model.AddMember(new Member(15, n8, n12, s14, mat));
        model.AddMember(new Member(16, n11, n12, s15, mat));
        model.AddMember(new Member(17, n10, n12, s16, mat) { OffsetAtStart = new(-0.155213, -0.0446141, -0.178531) });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n2));
        model.AddSupport(Support.Fixed(n3));
        model.AddSupport(Support.Fixed(n4));
        var lc = new LoadCase("Q").Add(new NodalLoad(n1, 0.100186, -1.73851, 0.661384, 1.08533, 0.490964, 0.147105)).Add(new NodalLoad(n3, -1.41935, 1.90864, -3.33502, -0.512179, -0.483551, -1.3731)).Add(new NodalLoad(n7, -0.0922574, 0.186924, -2.48483, -0.690884, -0.197539, -1.52513)).Add(new NodalLoad(n8, 4.02568, -0.0146459, -1.12845, -1.08011, -0.707077, -0.696575)).Add(new NodalLoad(n9, -1.12909, -2.35655, -3.38947, -0.793508, 1.66945, -0.880968));
        model.AddLoadCase(lc);
        var large = LargeDisplacementAnalysis.Run(model, lc, steps: 10)[^1].Displacements;
        var linear = LinearStaticAnalysis.Run(model, lc);
        var scale = model.Nodes.Max(n => Math.Abs(linear.Displacement(n.Id).Uz));
        foreach (var n in model.Nodes)
        {
            Near(linear.Displacement(n.Id).Uz, large[n.Id].Uz, absolute: 0.05 * scale);
        }
    }
}
