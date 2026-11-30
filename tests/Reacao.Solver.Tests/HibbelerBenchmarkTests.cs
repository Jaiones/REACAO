using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Exemplos resolvidos de HIBBELER, R. C. Análise das Estruturas, 8ª ed., caps. 15 (vigas) e 16 (pórticos planos)
/// pelo método da rigidez. Unidades: kN e m. O livro usa rotação anti-horária positiva no plano do desenho;
/// no plano XZ do Reação isso é −Ry. O livro publica 3 ou 4 algarismos; a tolerância segue esse arredondamento.
/// </summary>
public class HibbelerBenchmarkTests
{
    /// <summary>
    /// Exemplo 15.1 (p. 435–436): viga de dois trechos de 2 m, apoiada na ponta esquerda e no meio, com balanço à
    /// direita e 5 kN para baixo na ponta. Respostas: rotação na ponta −16,67/EI, flecha na ponta −26,67/EI, rotação
    /// no apoio do meio −6,67/EI, rotação no apoio esquerdo 3,33/EI; reações de 10 kN no meio e −5 kN à esquerda.
    /// </summary>
    [Fact]
    public void Hibbeler_exemplo_15_1_viga_com_balanco()
    {
        var model = StructuralModel.Plane();
        var left = model.AddPlaneNode(1, 0, 0);
        var mid = model.AddPlaneNode(2, 2, 0);
        var tip = model.AddPlaneNode(3, 4, 0);
        model.AddMember(Frame(1, left, mid));
        model.AddMember(Frame(2, mid, tip));
        model.AddSupport(Support.Pinned(left));
        model.AddSupport(Support.RollerZ(mid));
        var lc = model.AddLoadCase(new LoadCase("15.1").Add(new NodalLoad(tip, Fz: -5)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-16.67 / EI, -r.Displacement(3).Ry, relative: 3e-4);
        Near(-26.67 / EI, r.Displacement(3).Uz, relative: 3e-4);
        Near(-6.67 / EI, -r.Displacement(2).Ry, relative: 6e-4);
        Near(3.33 / EI, -r.Displacement(1).Ry, relative: 1.1e-3);
        Near(10, r.Reaction(2).Fz, relative: 1e-9);
        Near(-5, r.Reaction(1).Fz, relative: 1e-9);
    }

    /// <summary>
    /// Exemplo 15.2 (p. 437–438): viga composta de dois membros de comprimento L ligados por pino, engastada à
    /// esquerda e sobre rolo à direita, com momento M0 aplicado na ponta direita. Respostas: rotações no pino de
    /// M0·L/2EI (membro 1) e −M0·L/6EI (membro 2), flecha do pino M0·L²/3EI, rotação na ponta direita −2·M0·L/3EI e
    /// cortante M0/L no membro 1. Num programa, o pino é a rótula na extremidade de um dos membros; a rotação que o
    /// nó registra é a do membro contínuo.
    /// </summary>
    [Fact]
    public void Hibbeler_exemplo_15_2_viga_composta_com_pino()
    {
        const double l = 3, m0 = 12;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var pin = model.AddPlaneNode(2, l, 0);
        var b = model.AddPlaneNode(3, 2 * l, 0);
        // Rótula na extremidade do membro 1: o nó acompanha a rotação do membro 2.
        model.AddMember(Frame(1, a, pin, releaseJ: true));
        model.AddMember(Frame(2, pin, b));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerZ(b));
        // O livro aplica −M0 (horário) na ponta; no plano XZ, horário é +My.
        var lc = model.AddLoadCase(new LoadCase("15.2").Add(new NodalLoad(b, My: m0)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(m0 * l * l / (3 * EI), r.Displacement(2).Uz, relative: 1e-9);
        Near(-m0 * l / (6 * EI), -r.Displacement(2).Ry, relative: 1e-9);
        Near(-2 * m0 * l / (3 * EI), -r.Displacement(3).Ry, relative: 1e-9);
        Near(m0 / l, Math.Abs(r.InternalForcesAt(1, l / 2).Vz), relative: 1e-9);
        Near(m0 / l, Math.Abs(r.Reaction(3).Fz), relative: 1e-9);
        Near(0, r.InternalForcesAt(1, l).My, absolute: 1e-9);
    }

    /// <summary>
    /// Exemplo 15.3 (p. 438–439): viga de dois vãos de 2 m sobre três apoios, com binários de 4 kN·m nas pontas e
    /// recalque de 1,5 mm no apoio central. E = 200 GPa, I = 22(10⁻⁶) m⁴. Respostas: rotações de ±0,001580 rad nas
    /// pontas e zero no meio; reações de −0,525 kN nas pontas e 1,05 kN no meio.
    /// </summary>
    [Fact]
    public void Hibbeler_exemplo_15_3_viga_com_recalque_de_apoio()
    {
        var mat = new Material("15.3", 200e6);
        var sec = Section.Plane("15.3", 1e-2, 22e-6);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 2, 0);
        var n3 = model.AddPlaneNode(3, 4, 0);
        model.AddMember(new Member(1, n1, n2, sec, mat));
        model.AddMember(new Member(2, n2, n3, sec, mat));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        model.AddSupport(Support.RollerZ(n3));
        // Livro: −4 kN·m no nó da esquerda e +4 kN·m no da direita (anti-horário positivo); no plano XZ, My = −M.
        var lc = model.AddLoadCase(new LoadCase("15.3")
            .Add(new NodalLoad(n1, My: 4))
            .Add(new NodalLoad(n3, My: -4))
            .Add(new SupportDisplacement(n2, Uz: -0.0015)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(0.001580, -r.Displacement(3).Ry, relative: 5e-4);
        Near(0, r.Displacement(2).Ry, absolute: 1e-12);
        Near(-0.001580, -r.Displacement(1).Ry, relative: 5e-4);
        Near(-0.525, r.Reaction(1).Fz, relative: 1e-3);
        Near(1.05, r.Reaction(2).Fz, relative: 1e-3);
        Near(-0.525, r.Reaction(3).Fz, relative: 1e-3);
    }

    /// <summary>
    /// Exemplo 15.4 (p. 440–441): viga engastada em A e sobre rolos em B (6 m) e C (8 m); 32 kN/m em AB e 48 kN no
    /// meio de BC. E = 200 GPa, I = 216(10⁶) mm⁴. Respostas: rotação em C de −0,2778(10⁻³) rad, rotação em B de
    /// 0,8333(10⁻³) rad e momento em A de 108 kN·m.
    /// </summary>
    [Fact]
    public void Hibbeler_exemplo_15_4_viga_continua()
    {
        var mat = new Material("15.4", 200e6);
        var sec = Section.Plane("15.4", 1e-2, 216e-6);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 6, 0);
        var c = model.AddPlaneNode(3, 8, 0);
        var ab = model.AddMember(new Member(1, a, b, sec, mat));
        var bc = model.AddMember(new Member(2, b, c, sec, mat));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerZ(b));
        model.AddSupport(Support.RollerZ(c));
        var lc = model.AddLoadCase(new LoadCase("15.4")
            .Add(new MemberUniformLoad(ab, LoadDirection.GlobalZ, -32))
            .Add(new MemberPointLoad(bc, LoadDirection.GlobalZ, -48, 1)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-0.2778e-3, -r.Displacement(3).Ry, relative: 2e-4);
        Near(0.8333e-3, -r.Displacement(2).Ry, relative: 2e-4);
        Near(-108, r.InternalForcesAt(1, 0).My, relative: 1e-6);
        Near(108, Math.Abs(r.Reaction(1).My), relative: 1e-6);
    }

    /// <summary>
    /// Exemplo 15.5 (p. 441–443): viga de 4 m com carga P no meio; a ponta esquerda desliza na vertical sem girar e a
    /// direita é engastada. Respostas: flecha sob a carga −1,667P/EI, rotação sob a carga P/EI, flecha na ponta
    /// deslizante −2,667P/EI; momento −0,5P na ponta deslizante, reação vertical P e momento −1,5P no engaste.
    /// </summary>
    [Fact]
    public void Hibbeler_exemplo_15_5_viga_com_apoio_deslizante()
    {
        const double p = 10;
        var model = StructuralModel.Plane();
        var left = model.AddPlaneNode(1, 0, 0);
        var mid = model.AddPlaneNode(2, 2, 0);
        var right = model.AddPlaneNode(3, 4, 0);
        model.AddMember(Frame(1, left, mid));
        model.AddMember(Frame(2, mid, right));
        // Apoio deslizante: impede o giro (e o deslocamento ao longo do eixo), libera o deslocamento vertical.
        model.AddSupport(new Support(left, new[] { true, false, false, false, true, false }));
        model.AddSupport(Support.Fixed(right));
        var lc = model.AddLoadCase(new LoadCase("15.5").Add(new NodalLoad(mid, Fz: -p)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-1.667 * p / EI, r.Displacement(2).Uz, relative: 3e-4);
        Near(1.0 * p / EI, -r.Displacement(2).Ry, relative: 1e-9);
        Near(-2.667 * p / EI, r.Displacement(1).Uz, relative: 3e-4);
        Near(p, r.Reaction(3).Fz, relative: 1e-9);
        Near(0.5 * p, Math.Abs(r.Reaction(1).My), relative: 1e-9);
        Near(1.5 * p, Math.Abs(r.Reaction(3).My), relative: 1e-9);
        // Os dois momentos têm o mesmo sentido (ambos negativos na convenção do livro).
        Assert.True(r.Reaction(1).My * r.Reaction(3).My > 0);
    }

    /// <summary>
    /// Exemplo 16.1 (p. 451–453): pórtico de dois membros de 6 m. Viga do nó 1 (rolo que impede só o deslocamento
    /// vertical) ao nó 2; pilar do nó 2 para baixo até o engaste no nó 3; 20 kN horizontais no nó 2.
    /// I = 180(10⁶) mm⁴, A = 6000 mm², E = 200 GPa. Respostas: D1 = 17,51(10⁻³) m, D2 = −37,47(10⁻⁶) m,
    /// D3 = −2,505(10⁻³) rad, D4 = 17,51(10⁻³) m, D5 = 1,243(10⁻³) rad; reações −7,50 kN no rolo e, no engaste,
    /// −20 kN, 7,50 kN e 75 kN·m.
    /// </summary>
    [Fact]
    public void Hibbeler_exemplo_16_1_portico_de_dois_membros()
    {
        var mat = new Material("16.1", 200e6);
        var sec = Section.Plane("16.1", 6000e-6, 180e-6);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 6, 0);
        var n3 = model.AddPlaneNode(3, 6, -6);
        model.AddMember(new Member(1, n1, n2, sec, mat));
        model.AddMember(new Member(2, n2, n3, sec, mat));
        model.AddSupport(Support.RollerZ(n1));
        model.AddSupport(Support.Fixed(n3));
        var lc = model.AddLoadCase(new LoadCase("16.1").Add(new NodalLoad(n2, Fx: 20)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(17.51e-3, r.Displacement(2).Ux, relative: 5e-4);
        Near(-37.47e-6, r.Displacement(2).Uz, relative: 1e-3);
        Near(-2.505e-3, -r.Displacement(2).Ry, relative: 5e-4);
        Near(17.51e-3, r.Displacement(1).Ux, relative: 5e-4);
        Near(1.243e-3, -r.Displacement(1).Ry, relative: 1e-3);
        Near(-7.50, r.Reaction(1).Fz, relative: 1e-3);
        Near(-20, r.Reaction(3).Fx, relative: 1e-9);
        Near(7.50, r.Reaction(3).Fz, relative: 1e-3);
        Near(75, Math.Abs(r.Reaction(3).My), relative: 1e-3);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Exemplo 16.2 (p. 453–456): membro inclinado do engaste no nó 1 (0; 0) ao nó 2 (6; 4,5) e viga horizontal de 6 m
    /// até o engaste no nó 3, com 50 kN/m na viga. I = 225(10⁶) mm⁴, A = 7500 mm², E = 200 GPa.
    /// Respostas: D1 = 0,716 mm, D2 = −2,76 mm, D3 = −0,00261 rad; reações no nó 1 de 178,8 kN, 122,7 kN e
    /// 18,7 kN·m; no nó 3, −179,0 kN e, somando o engastamento perfeito da viga, 176,5 kN e 209,9 kN·m.
    /// Membro inclinado: normal de 216,6 kN de compressão, cortante 9,15 kN, momentos 18,7 e 50 kN·m nas pontas.
    /// </summary>
    [Fact]
    public void Hibbeler_exemplo_16_2_portico_com_membro_inclinado()
    {
        var mat = new Material("16.2", 200e6);
        var sec = Section.Plane("16.2", 7500e-6, 225e-6);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 6, 4.5);
        var n3 = model.AddPlaneNode(3, 12, 4.5);
        model.AddMember(new Member(1, n1, n2, sec, mat));
        var beam = model.AddMember(new Member(2, n2, n3, sec, mat));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n3));
        var lc = model.AddLoadCase(new LoadCase("16.2").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -50)));

        var r = LinearStaticAnalysis.Run(model, lc);

        // Os deslocamentos impressos no livro (0,716 mm; −2,76 mm; −0,00261 rad) ficam 0,5% a 0,7% abaixo da solução
        // do próprio sistema 3×3 do livro, que é 0,7194 mm, −2,775 mm e −0,002628 rad. O Reação dá esta solução.
        // As reações e esforços do livro derivam daqueles deslocamentos; a tolerância de 1% cobre a diferença.
        Near(0.7194e-3, r.Displacement(2).Ux, relative: 2e-4);
        Near(-2.775e-3, r.Displacement(2).Uz, relative: 2e-4);
        Near(-0.002628, -r.Displacement(2).Ry, relative: 2e-4);
        Near(0.716e-3, r.Displacement(2).Ux, relative: 1e-2);
        Near(-2.76e-3, r.Displacement(2).Uz, relative: 1e-2);
        Near(-0.00261, -r.Displacement(2).Ry, relative: 1e-2);

        Near(178.8, r.Reaction(1).Fx, relative: 1e-2);
        Near(122.7, r.Reaction(1).Fz, relative: 1e-2);
        Near(18.7, Math.Abs(r.Reaction(1).My), relative: 2e-2);
        Near(-179.0, r.Reaction(3).Fx, relative: 1e-2);
        Near(176.5, r.Reaction(3).Fz, relative: 1e-2);
        Near(209.9, Math.Abs(r.Reaction(3).My), relative: 1e-2);

        var start = r.InternalForcesAt(1, 0);
        var end = r.InternalForcesAt(1, 7.5);
        Near(-216.6, start.N, relative: 1e-2);
        Near(9.15, Math.Abs(start.Vz), relative: 2e-2);
        Near(18.7, Math.Abs(start.My), relative: 2e-2);
        Near(50, Math.Abs(end.My), relative: 2e-2);
        Assert.True(r.Equilibrium.IsSatisfied());
    }
}
