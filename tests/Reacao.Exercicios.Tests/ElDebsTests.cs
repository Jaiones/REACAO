using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Exercicios.Tests;

/// <summary>M. K. El Debs, <i>Concreto pré-moldado: fundamentos e aplicações</i>, EESC-USP, 2000.</summary>
public sealed class ElDebsTests
{
    /// <summary>
    /// Anexo C, Figura C2: momentos de bloqueio da viga de pré-moldado com ligações deformáveis diferentes nas duas pontas
    /// e carga uniforme, Mi = 3γi·(2 − γj)/(4 − γi·γj)·q·ℓ²/12, com γ = 1/(1 + 3·EI/(k·ℓ)).
    /// </summary>
    [Theory]
    [InlineData(2e4, 8e4)]
    [InlineData(5e3, 0)]
    [InlineData(1e12, 3e4)]
    public void Viga_com_ligacoes_deformaveis_diferentes(double ki, double kj)
    {
        const double l = 8, q = 30, ei = 1e5;
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, l, 0, 0));
        var beam = model.AddMember(new Member(1, a, b, new Section("Viga", 1, 1e-2, 1e-2, 1e-2), new Material("C", ei / 1e-2, 0, ei / 2e-2))
        {
            ConnectionAtStart = new EndConnection(My: ki),
            ConnectionAtEnd = new EndConnection(My: kj),
        });
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var r = LinearStaticAnalysis.Run(model, model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q))));

        double Gamma(double k) => k == 0 ? 0 : 1 / (1 + 3 * ei / (k * l));
        var (gi, gj) = (Gamma(ki), Gamma(kj));
        double Book(double near, double far) => 3 * near * (2 - far) / (4 - near * far) * q * l * l / 12;
        Assert.Equal(-Book(gi, gj), r.InternalForcesAt(1, 0).My, 1e-6 * q * l * l);
        Assert.Equal(-Book(gj, gi), r.InternalForcesAt(1, l).My, 1e-6 * q * l * l);
    }
}
