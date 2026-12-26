using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Combinação resolvida como caso único que lê as cargas das barras de cada caso em vez de guardar a sua cópia
/// majorada (<see cref="CombinationAnalysis.ShareCaseLoads"/>). Não é cálculo novo: os esforços ao longo das barras
/// têm de sair iguais aos da mesma combinação com a cópia, inclusive com um tirante frouxo, que não guarda carga.
/// </summary>
public sealed class SharedCaseLoadsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Combinacao_com_as_cargas_dos_casos_da_os_mesmos_esforcos(bool secondOrder)
    {
        var steel = new Material("aço", 200e6, 78.5, 77e6);
        var frame = new Section("perfil", 0.006, 8e-5, 2e-5, 2e-7);
        var rod = new Section("tirante", 3e-4, 1e-9, 1e-9, 1e-10);
        var m = new StructuralModel();
        var (a, b, c, d) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 4), m.AddNode(3, 6, 0, 4), m.AddNode(4, 6, 0, 0));
        var left = m.AddMember(new Member(1, a, b, frame, steel));
        var beam = m.AddMember(new Member(2, b, c, frame, steel));
        m.AddMember(new Member(3, c, d, frame, steel));
        m.AddMember(new Member(4, a, c, rod, steel) { AxialLimit = AxialLimit.TensionOnly });
        m.AddMember(new Member(5, d, b, rod, steel) { AxialLimit = AxialLimit.TensionOnly });
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(d));
        var g = m.AddLoadCase(new LoadCase("G", includeSelfWeight: true)
            .Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -8))
            .Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -15, 2.5)));
        var w = m.AddLoadCase(new LoadCase("W").Add(new NodalLoad(b, Fx: 12)).Add(new MemberUniformLoad(left, LoadDirection.GlobalX, 1.5)));
        var t = m.AddLoadCase(new LoadCase("T").Add(new MemberTemperatureLoad(beam, 20, GradientZ: 15)));
        var combination = new LoadCombination("ELU", [(g, 1.25), (w, 1.4), (t, 0.6)]);

        AnalysisResult Solve() => secondOrder ? CombinationAnalysis.RunSecondOrder(m, combination) : CombinationAnalysis.RunAsSingleCase(m, combination);
        var copied = Solve();
        var shared = Solve();
        Assert.True(CombinationAnalysis.ShareCaseLoads(shared, combination));

        // Com as fatorações compartilhadas, o engastamento de cada barra é somado do de cada caso (também na segunda vez, já guardado).
        var factors = new LinearStaticAnalysis.FactorCache();
        AnalysisResult[] others = secondOrder ? [shared]
            : [shared, CombinationAnalysis.RunAsSingleCase(m, combination, factors), CombinationAnalysis.RunAsSingleCase(m, combination, factors)];

        // O tirante 5 fica frouxo com o vento empurrando para +x (sem esforço, sem carga própria no resultado).
        Assert.Equal(0, copied.InternalForcesAt(5, 1).N, 1e-9);
        foreach (var other in others)
        foreach (var member in m.Members)
        {
            Assert.Equal(copied.LoadBreakpoints(member.Id).Distinct().Order(), other.LoadBreakpoints(member.Id).Distinct().Order());
            for (var i = 0; i <= 20; i++)
            {
                var x = member.Length * i / 20;
                var (e, s) = (copied.InternalForcesAt(member.Id, x), other.InternalForcesAt(member.Id, x));
                foreach (var (u, v) in new[] { (e.N, s.N), (e.Vy, s.Vy), (e.Vz, s.Vz), (e.T, s.T), (e.My, s.My), (e.Mz, s.Mz) })
                    Assert.Equal(u, v, 1e-9);
                var (de, ds) = (copied.DeflectionAt(member.Id, x), other.DeflectionAt(member.Id, x));
                Assert.Equal(de.Uz, ds.Uz, 1e-12);
                Assert.Equal(de.Ux, ds.Ux, 1e-12);
            }
        }
    }

    /// <summary>
    /// Resultado guardado com os esforços das barras em vetor único (<see cref="AnalysisResult.Pack"/>): não é cálculo
    /// novo, as leituras têm de sair iguais bit a bit às do resultado sem compactar, em 1ª e 2ª ordem.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resultado_compactado_le_os_mesmos_numeros(bool secondOrder)
    {
        var steel = new Material("aço", 200e6, 78.5, 77e6);
        var frame = new Section("perfil", 0.006, 8e-5, 2e-5, 2e-7);
        var m = new StructuralModel();
        var (a, b, c, d) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 4), m.AddNode(3, 6, 0, 4), m.AddNode(4, 6, 0, 0));
        m.AddMember(new Member(1, a, b, frame, steel));
        var beam = m.AddMember(new Member(2, b, c, frame, steel));
        m.AddMember(new Member(3, c, d, frame, steel));
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(d));
        var g = m.AddLoadCase(new LoadCase("G", includeSelfWeight: true).Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -8)));
        var w = m.AddLoadCase(new LoadCase("W").Add(new NodalLoad(b, Fx: 12)));
        var combination = new LoadCombination("ELU", [(g, 1.25), (w, 1.4)]);

        AnalysisResult Solve() => secondOrder ? CombinationAnalysis.RunSecondOrder(m, combination) : CombinationAnalysis.RunAsSingleCase(m, combination);
        var plain = Solve();
        var packed = Solve();
        packed.Pack();
        Assert.Equal(secondOrder, packed.SecondOrder is not null);
        foreach (var member in m.Members)
        {
            Assert.Equal(plain.MemberEnd(member.Id), packed.MemberEnd(member.Id));
            Assert.Equal(plain.NodeForces[member.Id], packed.NodeForces[member.Id]);
            if (secondOrder)
            {
                Assert.Equal(plain.SecondOrder![member.Id].Axial, packed.SecondOrder![member.Id].Axial);
                Assert.Equal(plain.SecondOrder[member.Id].Ends, packed.SecondOrder[member.Id].Ends);
            }

            for (var i = 0; i <= 10; i++)
                Assert.Equal(plain.InternalForcesAt(member.Id, member.Length * i / 10), packed.InternalForcesAt(member.Id, member.Length * i / 10));
        }

        Assert.Equal(plain.EndForces, packed.EndForces);
    }
}
