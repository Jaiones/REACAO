using Reacao.Core.Model;

namespace Reacao.Solver.Tests;

/// <summary>
/// As barras de contato que a previsão abre com uma fatoração só, contra a análise do programa que desliga as barras só de
/// compressão e fatora de novo a cada tentativa.
/// </summary>
public class ContactPredictionTests
{
    /// <summary>Viga engastada na ponta e apoiada em 12 calços que não puxam, com cargas sorteadas, mais para baixo que para cima.</summary>
    private static (StructuralModel Model, LoadCase Load, List<Member> Contacts) Beam(int seed, AxialLimit limit, bool fixedStart = true)
    {
        var random = new Random(seed);
        var model = new StructuralModel();
        var steel = new Material("Aço", 200e6, ShearModulus: 77e6);
        var beam = new Section("Viga", 0.006, 1e-4, 1e-5, 1e-7);
        var contact = new Section("Calço", 1e-4, 1e-10, 1e-10, 1e-10);
        var load = new LoadCase("Sorteio");
        var contacts = new List<Member>();
        var previous = model.AddNode(1, 0, 0, 1);
        model.AddSupport(fixedStart ? Support.Fixed(previous) : new Support(previous, [true, true, false, true, false, true]));
        for (var i = 1; i <= 12; i++)
        {
            var node = model.AddNode(i + 1, 0.5 * i, 0, 1);
            var ground = model.AddNode(i + 101, 0.5 * i, 0, 0);
            model.AddSupport(Support.Fixed(ground));
            model.AddMember(new Member(i, previous, node, beam, steel));
            contacts.Add(model.AddMember(new Member(i + 100, node, ground, contact, steel, MemberBehavior.Truss) { AxialLimit = limit }));
            load.Add(new NodalLoad(node, Fz: random.Next(-100, 61)));
            previous = node;
        }

        model.AddLoadCase(load);
        return (model, load, contacts);
    }

    [Fact]
    public void Preve_as_mesmas_barras_que_a_analise_por_tentativas()
    {
        var partial = 0;
        for (var seed = 1; seed <= 30; seed++)
        {
            var (oneSided, load, bars) = Beam(seed, AxialLimit.CompressionOnly);
            var exact = LinearStaticAnalysis.Run(oneSided, load);
            var expected = bars.Where(b => Math.Abs(exact.MemberEnd(b.Id).FxJ) < 1e-9).Select(b => b.Id).ToList();

            var (closed, sameLoad, contacts) = Beam(seed, AxialLimit.None);
            var factors = new LinearStaticAnalysis.FactorCache();
            var result = LinearStaticAnalysis.Run(closed, sameLoad, factors);
            var open = ContactPrediction.Of(closed, sameLoad, contacts, factors)!.Open(result)!;

            Assert.Equal(expected, open.Order());
            partial += expected.Count is > 0 and < 12 ? 1 : 0;
        }

        Assert.True(partial > 10, $"só {partial} sorteios abrem parte dos calços");
    }

    /// <summary>Solta no engaste e puxada para cima, a viga só tem os calços: sem eles é mecanismo, e não há previsão.</summary>
    [Fact]
    public void Sem_previsao_quando_abrir_deixa_mecanismo()
    {
        var (model, _, contacts) = Beam(1, AxialLimit.None, fixedStart: false);
        var up = model.AddLoadCase(new LoadCase("Para cima"));
        contacts.ForEach(b => up.Add(new NodalLoad(b.Start, Fz: 10)));
        var factors = new LinearStaticAnalysis.FactorCache();
        var result = LinearStaticAnalysis.Run(model, up, factors);
        Assert.Null(ContactPrediction.Of(model, up, contacts, factors)!.Open(result));
    }

    [Fact]
    public void Sem_a_fatoracao_do_modelo_nao_ha_previsao()
    {
        var (model, load, contacts) = Beam(1, AxialLimit.None);
        Assert.Null(ContactPrediction.Of(model, load, contacts, new LinearStaticAnalysis.FactorCache()));
    }
}
