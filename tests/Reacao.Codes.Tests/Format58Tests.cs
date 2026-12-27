using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 58 (ADR 0280): nó viga–pilar com dimensão na análise.</summary>
public class Format58Tests
{
    [Fact]
    public void Beam_column_joint_options_round_trip_and_default_to_off()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        var off = ModelFile.ToJson(m);
        Assert.DoesNotContain("rigidJoints", off);
        Assert.DoesNotContain("flexibleWideColumns", off);
        var old = JsonNode.Parse(off)!.AsObject();
        old["format"] = 57;
        Assert.True(ModelFile.FromJson(old.ToJsonString()).Analysis.IsDefault);

        foreach (var (rigid, flexible) in new[] { (true, false), (false, true), (true, true) })
        {
            m.Analysis = AnalysisSettings.Default with { RigidJoints = rigid, FlexibleWideColumns = flexible, MemberDivisions = 4 };
            Assert.Equal(m.Analysis, ModelFile.FromJson(ModelFile.ToJson(m)).Analysis);
        }
    }
}
