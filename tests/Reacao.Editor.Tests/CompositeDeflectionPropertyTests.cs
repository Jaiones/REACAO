using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Viga mista biapoiada, do cálculo à verificação (sorteio, quinta rodada): a flecha verificada tem de ser a conta fechada
/// 5·q·L⁴/(384·E·I_ef,ℓ), e a não escorada soma a parcela do concreto fresco no perfil sozinho (NBR 8800:2024, L.5.2.3).
/// </summary>
public sealed class CompositeDeflectionPropertyTests
{
    public static TheoryData<int> Seeds()
    {
        var first = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 1;
        var count = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 6;
        return new(Enumerable.Range(first, count));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Deflection_uses_the_composite_inertia_once(int seed)
    {
        var random = new Random(seed);
        string[] names = ["W 360 x 44,6", "W 460 x 52,0", "W 530 x 66,0", "W 610 x 101,0"];
        var name = names[random.Next(names.Length)];
        var profile = ProfileCatalogs.Gerdau.TryFind(name, out var p) ? p : throw new InvalidOperationException(name);
        var span = 6 + 0.5 * random.Next(13);
        var spacing = 2 + 0.25 * random.Next(5);
        var q = 5 + random.Next(16);
        var shored = random.Next(2) == 0;
        var parts = 1 + random.Next(3); // barra dividida no cálculo

        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, span, 0, 0);
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, [false, true, true, true, false, false]));
        var beam = model.AddMember(new Member(1, a, b, profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Criterion = new CriterionLink("viga de piso")
            {
                Options = new Dictionary<string, string>
                {
                    [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.Fck] = "25",
                    [CompositeBeamKeys.BeamSpacing] = spacing.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    [CompositeBeamKeys.StudCount] = "60", [CompositeBeamKeys.StudDiameter] = "0.019", [CompositeBeamKeys.Shored] = shored ? "true" : "false",
                },
            },
            Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(350) } },
        });
        var load = new LoadCase("Q").Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -q, -q));
        model.AddLoadCase(load);
        model.AddCombination(new LoadCombination("ELU", [(load, 1.4)]));
        model.AddCombination(new LoadCombination("ELS", [(load, 1.0)]));

        var document = ModelBridge.FromModel(model);
        document = document with { Analysis = document.Analysis with { MemberDivisions = parts } };
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        var result = new SteelMemberDesigner().Check(model, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken).Single();

        var check = result.Checks.Single(c => c.Id == "nbr8800.flecha.total");
        double S(string n) => check.Trail.Symbols.Single(s => s.Name == n).Value;
        double Bending(double w, double i) => 5 * w * Math.Pow(span, 4) / (384 * SteelGrades.A572Grade50.ElasticModulus * i);
        // Mais a deformação por cortante da alma do perfil (Timoshenko): q·L²/(8·G·As), As do catálogo (Gere, Mecânica dos
        // Materiais, cap. 9); a laje não entra nessa parcela.
        var shear = q * span * span / (8 * SteelGrades.A572Grade50.ShearModulus * profile.ToCoreSection(shearDeformation: true).ShearAreaZ);
        var hand = Bending(q, S("I_ef,ℓ"));
        Assert.True(Math.Abs(check.Trail.Value - hand - shear) < 0.03 * (hand + shear),
            $"semente {seed}: {name}, L = {span}, flecha {check.Trail.Value * 1000:0.00} mm, à mão {(hand + shear) * 1000:0.00} mm");

        var fresh = Bending(78.5 * profile.Properties.Area + 25 * 0.10 * spacing, S("I_a"));
        var total = hand + fresh * (1 - S("I_a") / S("I_ef,ℓ"));
        if (Math.Abs(total / (span / 350) - 1) > 0.05)
            Assert.Equal(!shored && total > span / 350, result.Notes.Any(n => n.Id == PendingChecks.UnshoredCamber));
    }

    /// <summary>
    /// Viga mista de fachada com carga vertical e vento na horizontal: a laje entra só na parcela vertical; a horizontal é
    /// 5·q·L⁴/(384·E·I_y) do perfil (mais o cortante das mesas, abaixo de 2 %), e as duas se somam em quadratura.
    /// </summary>
    [Fact]
    public void Flecha_horizontal_da_viga_mista_nao_leva_o_fator_da_laje()
    {
        const double span = 6, q = 10, wind = 2;
        var profile = ProfileCatalogs.Gerdau.TryFind("W 360 x 44,6", out var p) ? p : throw new InvalidOperationException();
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, span, 0, 0));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, [false, true, true, true, false, false]));
        var beam = model.AddMember(new Member(1, a, b, profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Criterion = new CriterionLink("viga de piso")
            {
                Options = new Dictionary<string, string>
                {
                    [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.Fck] = "25", [CompositeBeamKeys.BeamSpacing] = "2.5",
                    [CompositeBeamKeys.StudCount] = "60", [CompositeBeamKeys.StudDiameter] = "0.019",
                },
            },
            Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(350) } },
        });
        var load = new LoadCase("Q").Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -q, -q)).Add(new MemberDistributedLoad(beam, LoadDirection.GlobalY, wind, wind));
        model.AddLoadCase(load);
        model.AddCombination(new LoadCombination("ELU", [(load, 1.4)]));
        model.AddCombination(new LoadCombination("ELS", [(load, 1.0)]));

        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        var trail = new SteelMemberDesigner().Check(model, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken).Single()
            .Checks.Single(c => c.Id == "nbr8800.flecha.total").Trail;
        double S(string n) => trail.Symbols.Single(s => s.Name == n).Value;
        var hand = 5 * wind * Math.Pow(span, 4) / (384 * SteelGrades.A572Grade50.ElasticModulus * profile.Properties.Iy);
        Assert.InRange(S("δ_h"), hand, 1.02 * hand);
        // A parcela de cortante da alma (δ_v) não passa pelo fator da laje.
        var dv = trail.Symbols.SingleOrDefault(s => s.Name == "δ_v")?.Value ?? 0;
        Assert.True(dv > 0);
        Assert.Equal(double.Hypot((S("δ_a") - dv) * S("I_a") / S("I_ef,ℓ") + dv, S("δ_h")), trail.Value, 1e-9);
    }

    [Fact]
    public void Contraflecha_do_concreto_fresco_desconta_a_flecha_da_nao_escorada()
    {
        // NBR 8800:2024, Tabela B.1 (δ_0, contraflecha) e L.5.2.3: a contraflecha é o que a soma passa do limite, ao
        // milímetro para cima, até a flecha do peso próprio e do concreto fresco no perfil sozinho (δ_c). W 360 x 44,6 com
        // 9 m, vigas a 3 m e 8 kN/m.
        var profile = ProfileCatalogs.Gerdau.TryFind("W 360 x 44,6", out var p) ? p : throw new InvalidOperationException();
        var (span, q) = (9.0, 8.0);
        MemberCheckResult Run(bool camber)
        {
            var model = new StructuralModel();
            var a = model.AddNode(1, 0, 0, 0);
            var b = model.AddNode(2, span, 0, 0);
            model.AddSupport(Support.Pinned(a));
            model.AddSupport(new Support(b, [false, true, true, true, false, false]));
            var options = new Dictionary<string, string>
            {
                [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.Fck] = "25", [CompositeBeamKeys.BeamSpacing] = "3",
                [CompositeBeamKeys.StudCount] = "60", [CompositeBeamKeys.StudDiameter] = "0.019", [CompositeBeamKeys.Shored] = "false",
            };
            if (camber)
                options[CompositeBeamKeys.CamberFresh] = "true";
            var beam = model.AddMember(new Member(1, a, b, profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
            {
                Criterion = new CriterionLink("viga de piso") { Options = options },
                Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(350) } },
            });
            var load = new LoadCase("Q").Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -q, -q));
            model.AddLoadCase(load);
            model.AddCombination(new LoadCombination("ELU", [(load, 1.4)]));
            model.AddCombination(new LoadCombination("ELS", [(load, 1.0)]));
            var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
            return new SteelMemberDesigner().Check(model, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken).Single();
        }

        var without = Run(false);
        Assert.Contains(without.Notes, n => n.Id == PendingChecks.UnshoredCamber);
        var with = Run(true);
        var fresh = with.Checks.Single(c => c.Id == "nbr8800.mista.construcao").Trail.Symbols.Single(s => s.Name == "δ_c").Value;
        var needed = int.Parse(System.Text.RegularExpressions.Regex.Match(without.Notes.Single(n => n.Id == PendingChecks.UnshoredCamber).Message, @"pelo menos (\d+) mm").Groups[1].Value);
        var note = Assert.Single(with.Notes, n => n.Id == "VIGA_MISTA_CONTRAFLECHA_ADOTADA");
        Assert.True(needed <= Math.Floor(fresh * 1000));
        Assert.Contains($"contraflecha de {needed} mm", note.Message);
        Assert.DoesNotContain(with.Notes, n => n.Id == PendingChecks.UnshoredCamber);
    }
}
