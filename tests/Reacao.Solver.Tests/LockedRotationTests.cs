using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Rotações sem rigidez travadas automaticamente também na análise modal e na flambagem (roteiro v0.4, item 4.4c):
/// a inércia de rotação num nó travado não pode virar modo de vibração com a rigidez fictícia da trava.
/// </summary>
public class LockedRotationTests
{
    /// <summary>
    /// Massa m num nó preso por três barras de treliça ortogonais (x, y, z), engastadas na outra ponta, sem massa
    /// própria. Cada direção é um oscilador de um grau de liberdade com k = EA/L: ωn = √(k/m) (Chopra, Dynamics of
    /// Structures, 4ª ed., seção 2.1). O nó recebe também inércia de rotação, que nenhuma barra resiste: antes, as
    /// três rotações travadas apareciam como modos espúrios de f = √(1/0,1)/2π ≈ 0,50 Hz.
    /// </summary>
    [Fact]
    public void Inercia_de_rotacao_em_no_travado_nao_gera_modo_espurio()
    {
        const double l = 2.0, mass = 1.5;
        var model = new StructuralModel();
        var center = model.AddNode(1, 0, 0, 0);
        var ends = new[] { model.AddNode(2, l, 0, 0), model.AddNode(3, 0, l, 0), model.AddNode(4, 0, 0, l) };
        for (var i = 0; i < ends.Length; i++)
        {
            model.AddSupport(Support.Fixed(ends[i]));
            model.AddMember(new Member(i + 1, center, ends[i], SpaceSection, Steel3D, MemberBehavior.Truss));
        }

        var r = ModalAnalysis.Run(model, 6, new ModalOptions
        {
            NodalMasses = new[] { new NodalMass(center, mass) { InertiaX = 0.1, InertiaY = 0.1, InertiaZ = 0.1 } },
        });

        var expected = Math.Sqrt(EA / l / mass) / (2 * Math.PI);
        Assert.Equal(3, r.Modes.Count);
        foreach (var mode in r.Modes)
        {
            Near(expected, mode.Frequency, relative: 1e-9);
        }

        Assert.Contains(r.Diagnostics, d => d.Code == "MASSA_ROTACAO_TRAVADA");
    }

    /// <summary>Sem inércia de rotação no nó travado, nada é retirado e o aviso não aparece.</summary>
    [Fact]
    public void Sem_inercia_de_rotacao_nao_ha_aviso()
    {
        var model = new StructuralModel();
        var center = model.AddNode(1, 0, 0, 0);
        var end = model.AddNode(2, 2, 0, 0);
        model.AddSupport(Support.Fixed(end));
        model.AddSupport(new Support(center, new[] { false, true, true, false, false, false }));
        model.AddMember(new Member(1, center, end, SpaceSection, Steel3D, MemberBehavior.Truss));

        var r = ModalAnalysis.Run(model, 1, new ModalOptions { NodalMasses = new[] { new NodalMass(center, 1.0) } });

        Near(Math.Sqrt(EA / 2.0) / (2 * Math.PI), r.Modes[0].Frequency, relative: 1e-9);
        Assert.DoesNotContain(r.Diagnostics, d => d.Code == "MASSA_ROTACAO_TRAVADA");
    }
}
