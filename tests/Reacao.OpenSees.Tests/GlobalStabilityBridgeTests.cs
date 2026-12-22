using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// B2 (NBR 8800, Anexo C, C.2.3) e γz (NBR 6118, 15.5.3) de galpão sem laje nem diafragma contra a 2ª ordem do OpenSees.
/// Cinco pórticos ligados só por escoras rotuladas: cada um anda o seu, e as fórmulas conferem pórtico a pórtico, com a
/// média dos dois topos (a carga vertical abre o pórtico inclinado para os dois lados, e isso não é translação) e as
/// cargas dele. O que <see cref="StoreyBuilder"/> tira do modelo tem de dar o pórtico que governa.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class GlobalStabilityBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    [Theory]
    [InlineData("uniforme")]
    [InlineData("vento num pórtico")]
    [InlineData("pórtico flexível")]
    [InlineData("pórtico pesado")]
    [InlineData("flexível e pesado")]
    [InlineData("pesado nos pilares")]
    [InlineData("oitão")]
    [InlineData("pórtico muito pesado")]
    public async Task Galpao_sem_diafragma(string name)
    {
        foreach (var gravity in name == "pórtico muito pesado" ? new[] { 5.0, 10, 20 } : new[] { 10.0, 25, 50 })
        {
            var (model, load) = Shed(name, gravity);
            var (_, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new StaticAnalysis(load, SecondOrder: true) }, tolerance: 1e-2);
            Assert.Equal(2, opensees.Results.Statics.Count);
            var first = LinearStaticAnalysis.Run(model, load);
            var governing = 0.0;
            for (var frame = 0; frame < 5; frame++)
            {
                var (left, right) = (10 * frame + 1, 10 * frame + 2);
                var shear = -first.Reaction(left).Fx - first.Reaction(right).Fx;
                if (shear < 1)
                {
                    continue; // Pórtico sem vento próprio: o cortante é só o que as escoras passam.
                }

                double Sway(EngineStaticResult r) => (r.Displacements[left + 2].Ux + r.Displacements[right + 3].Ux) / 2;
                var axial = -first.InternalForcesAt(left, 0).N - first.InternalForcesAt(right, 0).N;
                var drift = Sway(reacao.Statics[0]);
                var ratio = Sway(opensees.Results.Statics[1]) / Sway(opensees.Results.Statics[0]);
                var b2 = GlobalStability.Sway([new StoreyDrift(Height, drift, axial, shear, axial)]).Ratio;
                var gammaZ = GlobalStability.GammaZ([new StoreyData(Height, axial, shear, drift)]).GammaZ;
                governing = Math.Max(governing, ratio);
                Output.WriteLine($"{name}, q = {gravity / 2.5} kN/m, pórtico {frame + 1}: u₂/u₁ {ratio:F3}, B2 {b2:F3}, γz {gammaZ:F3}");
                Assert.Equal(1, b2 / ratio, 0.025);
                Assert.Equal(1, Sway(reacao.Statics[1]) / Sway(opensees.Results.Statics[1]), 5e-3);
                if (gammaZ <= 1.3)
                {
                    // O γz não tem o R_s (efeito P-δ nos pilares): fica até 6% abaixo da razão perto do limite de uso, 1,3.
                    Assert.InRange(gammaZ / ratio, 0.94, 1.01);
                }
            }

            var input = StoreyBuilder.Build(model, first, 0)!;
            var (built, builtZ) = (input.Drifts.Max(d => GlobalStability.Sway([d]).Ratio), GlobalStability.GammaZ(input.Storeys).GammaZ);
            Output.WriteLine($"{name}, q = {gravity / 2.5} kN/m, StoreyBuilder: u₂/u₁ {governing:F3}, B2 {built:F3}, γz {builtZ:F3}");
            Assert.Equal(1, built / governing, 0.025);
            if (builtZ <= 1.3)
            {
                Assert.InRange(builtZ / governing, 0.94, 1.01);
            }
        }
    }

    private const double Height = 6;

    private static (StructuralModel, LoadCase) Shed(string name, double gravity)
    {
        var model = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var column = new Section("pilar", 0.0060, 6e-5, 1e-5, 1e-6);
        var weak = new Section("pilar fraco", 0.0045, 3e-5, 7e-6, 1e-6);
        var beam = new Section("viga", 0.0060, 1e-4, 1e-5, 1e-6);
        var strut = new Section("escora", 0.002, 2e-6, 2e-6, 1e-7);
        var load = new LoadCase("ELU");
        Node[]? previous = null;
        for (var f = 0; f < 5; f++)
        {
            var (y, b) = (5.0 * f, 10 * f);
            var a = new[] { model.AddNode(b + 1, 0, y, 0), model.AddNode(b + 2, 15, y, 0), model.AddNode(b + 3, 0, y, Height), model.AddNode(b + 4, 7.5, y, 7), model.AddNode(b + 5, 15, y, Height) };
            var special = f == 2;
            var gable = f is 0 or 4;
            var c = special && name is ("pórtico flexível" or "flexível e pesado") ? weak : column;
            model.AddMember(new Member(b + 1, a[0], a[2], c, steel));
            model.AddMember(new Member(b + 2, a[1], a[4], c, steel));
            var q = gravity * (special && name is ("pórtico pesado" or "flexível e pesado") ? 3 : special && name == "pórtico muito pesado" ? 10 : 1) * (gable && name == "oitão" ? 0.5 : 1);
            foreach (var m in new[] { new Member(b + 3, a[2], a[3], beam, steel), new Member(b + 4, a[3], a[4], beam, steel) })
            {
                load.Add(new MemberUniformLoad(model.AddMember(m), LoadDirection.GlobalZ, name == "pesado nos pilares" ? 0 : -q / 2.5));
            }

            if (name == "pesado nos pilares")
            {
                load.Add(new NodalLoad(a[2], Fz: special ? -9 * gravity : -3 * gravity)).Add(new NodalLoad(a[4], Fz: special ? -9 * gravity : -3 * gravity));
            }

            // Contraventamento longitudinal: sem ele o plano fraco flambaria antes, e o OpenSees passa da carga crítica calado.
            foreach (var n in a[2..])
            {
                model.AddSupport(new Support(n, new[] { false, true, false, false, false, false }));
            }

            model.AddSupport(Support.Fixed(a[0]));
            model.AddSupport(Support.Fixed(a[1]));
            if (name != "vento num pórtico" || special)
            {
                load.Add(new NodalLoad(a[2], Fx: 12 * (gable && name == "oitão" ? 0.5 : 1)));
            }

            if (previous is not null)
            {
                for (var i = 2; i < 5; i++)
                {
                    model.AddMember(new Member(b + 3 + i, previous[i], a[i], strut, steel) { ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned });
                }
            }

            previous = a;
        }

        return (model, model.AddLoadCase(load));
    }
}
