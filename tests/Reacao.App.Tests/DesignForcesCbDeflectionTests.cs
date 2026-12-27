using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// 4.1b: esforços em qualquer ponto (Cb) e flecha relativa à corda, lidos do cálculo. Viga biapoiada de 6 m, W 460 x 52,0,
// 20 kN/m: M(x) = qx(L − x)/2 e flecha no meio 5qL⁴/384EI, mais qL²/8GAs com a distorção por cortante (solução fechada,
// Gere e Goodno, Mecânica dos Materiais, 7. ed., 2010, tabela G-2, caso 1; Timoshenko e Gere, Mecânica dos Sólidos,
// vol. 1, 1983, seção 7.7). A viga é lançada em duas barras de 3 m num grupo de flecha: a flecha de cada uma é medida
// na reta entre os apoios do grupo, não entre as pontas dela.
public sealed class DesignForcesCbDeflectionTests : IDisposable
{
    private const double L = 6, Q = 20;

    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static StructuralModel Beam(bool group, double lateral = 0)
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, L / 2, 0, 0);
        m.AddNode(3, L, 0, 0);
        var section = profile.ToCoreSection();
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), section, steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(3), [false, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -Q));
        q.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalZ, -Q));
        if (lateral != 0)
        {
            q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalY, lateral));
            q.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalY, lateral));
        }

        m.AddLoadCase(q);
        m.AddCombination("ELS", (q, 1.0));
        if (group)
            m.SetDeflectionGroup(new DeflectionGroup("Vão", [1, 2], new DeflectionLimits { Total = new DeflectionLimit(350) }));
        return m;
    }

    private ResultDesignForces Run(StructuralModel model)
    {
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        _s.Vm.RunAnalysisNow();
        return new ResultDesignForces(_s.Vm.ResultsView.Set);
    }

    [Fact]
    public void ForcesAt_reads_the_moment_anywhere_on_the_member()
    {
        var forces = Run(Beam(group: false));
        const double x = 1.2; // na barra 1, fora das seções L/20
        Assert.Equal(Q * x * (L - x) / 2, forces.ForcesAt(1, "ELS", x)!.My, 6);
        Assert.Null(forces.ForcesAt(1, "não existe", x));
        // O caso de carga sozinho (para a faixa de tensões da fadiga): aqui igual à combinação, com fator 1.
        Assert.Equal(Q * x * (L - x) / 2, forces.CaseForcesAt(1, "Q", x)!.My, 6);
    }

    [Fact]
    public void Deflection_is_measured_from_the_group_chord()
    {
        var model = Beam(group: true);
        // As áreas de cisalhamento do catálogo entram no cálculo (perfil de catálogo, viga de Timoshenko desde 26/12/2026).
        var section = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p.ToCoreSection(shearDeformation: true) : throw new InvalidOperationException();
        var material = model.GetMember(1).Material;
        var bending = 5 * Q * Math.Pow(L, 4) / (384 * material.ElasticModulus * section.InertiaY);
        var shear = section.ShearAreaZ > 0 && material.ShearModulus > 0 ? Q * L * L / (8 * material.ShearModulus * section.ShearAreaZ) : 0;

        var forces = Run(model);
        Assert.Equal(bending + shear, forces.Deflection(1, "ELS")!.Value, 1e-3 * bending);
        Assert.Equal(bending + shear, forces.Deflection(2, "ELS")!.Value, 1e-3 * bending);

        // Sem o grupo, cada barra de 3 m mede a flecha na própria corda, que desce com o nó do meio: bem menor.
        var alone = Run(Beam(group: false)).Deflection(1, "ELS")!.Value;
        Assert.InRange(alone, 0, 0.5 * bending);
    }

    /// <summary>
    /// Viga de rolamento (Tabela B.1 da NBR 8800): a flecha separada nos eixos locais. Com 20 kN/m para baixo e 2 kN/m de
    /// lado, a vertical é a do caso acima e a horizontal 5·q_h·L⁴/(384·E·I_z) (mesma solução fechada, eixo fraco), mais
    /// a parcela do cortante; a total é a resultante das duas no meio do vão.
    /// </summary>
    [Fact]
    public void Deflection_splits_into_local_axes()
    {
        const double h = 2;
        var model = Beam(group: true, lateral: h);
        // As áreas de cisalhamento do catálogo entram no cálculo (perfil de catálogo, viga de Timoshenko desde 26/12/2026).
        var section = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p.ToCoreSection(shearDeformation: true) : throw new InvalidOperationException();
        var (e, g) = (model.GetMember(1).Material.ElasticModulus, model.GetMember(1).Material.ShearModulus);
        var vertical = 5 * Q * Math.Pow(L, 4) / (384 * e * section.InertiaY) + Q * L * L / (8 * g * section.ShearAreaZ);
        var horizontal = 5 * h * Math.Pow(L, 4) / (384 * e * section.InertiaZ) + h * L * L / (8 * g * section.ShearAreaY);

        var forces = Run(model);
        var local = forces.DeflectionLocal(1, "ELS")!.Value;
        Assert.InRange(local.Z / vertical, 0.999, 1.03);
        Assert.InRange(local.Y / horizontal, 0.999, 1.03);
        Assert.Equal(Math.Sqrt(local.Z * local.Z + local.Y * local.Y), forces.Deflection(1, "ELS")!.Value, 1e-3 * vertical);
    }
}
