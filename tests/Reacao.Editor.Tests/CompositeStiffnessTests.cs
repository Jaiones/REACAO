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
/// Viga mista no cálculo (achado do prédio de aço de 5 pavimentos com laje mista): o Prepare põe na barra com critério
/// composite.* o fator I_ef/I_a da fachada de aço (NBR 8800:2024, L.5.2.2.1) e avisa quais barras mudaram.
/// </summary>
public sealed class CompositeStiffnessTests
{
    [Fact]
    public void Prepare_gives_the_composite_beam_the_effective_inertia()
    {
        var w460 = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 9, 0, 0);
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, new[] { false, true, true, true, false, false }));
        var beam = model.AddMember(new Member(1, a, b, w460.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial())
        {
            Criterion = new CriterionLink("viga de piso")
            {
                Options = new Dictionary<string, string>
                {
                    [CompositeBeamKeys.SlabThickness] = "0.10", [CompositeBeamKeys.Fck] = "20", [CompositeBeamKeys.BeamSpacing] = "2.8",
                    [CompositeBeamKeys.StudCount] = "31", [CompositeBeamKeys.StudDiameter] = "0.0159",
                },
            },
        });
        model.AddLoadCase(new LoadCase("Q").Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -10, -10)));
        var factor = SteelMemberDesigner.CompositeBendingFactor(model, beam)!.Value;

        var (prepared, messages, canRun) = AnalysisRunner.Prepare(ModelBridge.FromModel(model));

        Assert.True(canRun);
        Assert.Equal(factor, prepared!.Members.Single().Modifiers!.BendingY, 9);
        Assert.Contains(messages, m => m.Code == "VIGA_MISTA_RIGIDEZ");
        Assert.Null(model.Members.Single().Modifiers); // o modelo do usuário não muda
    }
}
