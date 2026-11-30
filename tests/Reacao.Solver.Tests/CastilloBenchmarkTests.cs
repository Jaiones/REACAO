using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Problemas resolvidos à mão e conferidos no Ftool em: SILVA CASTILLO, C. "Eficacia del Software Educativo en el
/// Análisis Estructural Clásico". Universidad Nacional de Piura, 2017, cap. 4. Os problemas vêm de Pytel e Singer
/// e de Hibbeler; cada teste cita a origem. Só dependem de EI relativo; os testes usam a seção plana de referência.
/// </summary>
public class CastilloBenchmarkTests
{
    /// <summary>
    /// Castillo, Problema 04, p. 124–126 (Pytel e Singer, Prob. 812): viga contínua de três vãos (4 m, 3 m, 4 m) sobre
    /// apoios simples. Vão 1: 400 N/m nos primeiros 3 m. Vão 2: carga triangular de 800 N/m (no segundo apoio) a zero.
    /// Vão 3: 600 N a 1 m e 700 N a 2 m do terceiro apoio. Resposta pela equação dos três momentos:
    /// M2 = −7560/17 = −444,71 N·m e M3 = −10365/17 = −609,71 N·m.
    /// </summary>
    [Fact]
    public void Castillo_problema_04_viga_continua_de_tres_vaos()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 4, 0);
        var n3 = model.AddPlaneNode(3, 7, 0);
        var n4 = model.AddPlaneNode(4, 11, 0);
        var s1 = model.AddMember(Frame(1, n1, n2));
        var s2 = model.AddMember(Frame(2, n2, n3));
        var s3 = model.AddMember(Frame(3, n3, n4));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        model.AddSupport(Support.RollerZ(n3));
        model.AddSupport(Support.RollerZ(n4));
        var lc = model.AddLoadCase(new LoadCase("Problema 04")
            .Add(new MemberDistributedLoad(s1, LoadDirection.GlobalZ, -400, -400, 0, 3))
            .Add(new MemberDistributedLoad(s2, LoadDirection.GlobalZ, -800, 0))
            .Add(new MemberPointLoad(s3, LoadDirection.GlobalZ, -600, 1))
            .Add(new MemberPointLoad(s3, LoadDirection.GlobalZ, -700, 2)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-7560.0 / 17, r.InternalForcesAt(2, 0).My, relative: 1e-9);
        Near(-10365.0 / 17, r.InternalForcesAt(3, 0).My, relative: 1e-9);
        Near(0, r.InternalForcesAt(1, 0).My, absolute: 1e-9);
        Near(0, r.InternalForcesAt(3, 4).My, absolute: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Castillo, Problema 09, p. 158–163 (Pytel e Singer, Prob. 873): viga contínua biengastada, vãos de 6 m e 4 m.
    /// 4500 N a 4 m do engaste esquerdo e 6000 N/m no segundo vão. Resposta (Cross e Ftool, Tabla 21):
    /// momentos de 1200, 5600 e 9200 N·m em A, B e C, tracionando a face de cima.
    /// </summary>
    [Fact]
    public void Castillo_problema_09_viga_continua_biengastada()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 6, 0);
        var c = model.AddPlaneNode(3, 10, 0);
        var ab = model.AddMember(Frame(1, a, b));
        var bc = model.AddMember(Frame(2, b, c));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerZ(b));
        model.AddSupport(Support.Fixed(c));
        var lc = model.AddLoadCase(new LoadCase("Problema 09")
            .Add(new MemberPointLoad(ab, LoadDirection.GlobalZ, -4500, 4))
            .Add(new MemberUniformLoad(bc, LoadDirection.GlobalZ, -6000)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-1200, r.InternalForcesAt(1, 0).My, relative: 1e-9);
        Near(-5600, r.InternalForcesAt(1, 6).My, relative: 1e-9);
        Near(-5600, r.InternalForcesAt(2, 0).My, relative: 1e-9);
        Near(-9200, r.InternalForcesAt(2, 4).My, relative: 1e-9);
    }

    /// <summary>
    /// Castillo, Problema 10, p. 164–167 (Hibbeler, Exemplo 12.5): pórtico sem deslocabilidade lateral. Pilar AB de
    /// 15 ft engastado em A; viga BC de 18 ft com 5 k/ft; trecho CE de 12 ft até um apoio fixo em E; pilar CD de 15 ft
    /// rotulado em D; 20 k horizontal em B. EI constante. Resposta por distribuição de momentos (Hibbeler):
    /// MA = 44,5, MB = 89,1, MC = 115 e momento no vão 101 k·ft; o Ftool dá 44,57, 89,14, 115,22 e 100,49 (Tabla 22).
    /// A distribuição de momentos é truncada: o teste aceita 0,5% contra Hibbeler e 0,05% contra o Ftool.
    /// </summary>
    [Fact]
    public void Castillo_problema_10_portico_indeslocavel()
    {
        var section = Section.Plane("EI constante", 1e4, I); // área grande: sem deformação axial, como no método manual
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 15);
        var c = model.AddPlaneNode(3, 18, 15);
        var d = model.AddPlaneNode(4, 18, 0);
        var e = model.AddPlaneNode(5, 30, 15);
        model.AddMember(new Member(1, a, b, section, Steel));
        var bc = model.AddMember(new Member(2, b, c, section, Steel));
        model.AddMember(new Member(3, c, d, section, Steel));
        model.AddMember(new Member(4, c, e, section, Steel));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Pinned(d));
        model.AddSupport(Support.Pinned(e));
        var lc = model.AddLoadCase(new LoadCase("Problema 10")
            .Add(new MemberUniformLoad(bc, LoadDirection.GlobalZ, -5))
            .Add(new NodalLoad(b, Fx: 20)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var ma = Math.Abs(r.InternalForcesAt(1, 0).My);
        var mb = Math.Abs(r.InternalForcesAt(2, 0).My);
        var mc = Math.Abs(r.InternalForcesAt(2, 18).My);
        var span = r.Diagram(2, 360).Max(s => s.My);

        Near(44.5, ma, relative: 5e-3);
        Near(89.1, mb, relative: 5e-3);
        Near(115, mc, relative: 5e-3);
        Near(101, span, relative: 6e-3);

        Near(44.57, ma, relative: 5e-4);
        Near(89.14, mb, relative: 5e-4);
        Near(115.22, mc, relative: 5e-4);
        Near(100.49, span, relative: 5e-4);
        Assert.True(r.Equilibrium.IsSatisfied());
    }
}
