using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 40 (ADR 0264): peças compostas e ligações de madeira.</summary>
public class Format40Tests
{
    private static readonly TimberFastener Nail = new(TimberFastenerType.Nail, 0.0044, 600e3);

    private static StructuralModel Model(MemberTimberBuiltUp? builtUp = null, TimberJoint? joint = null)
    {
        var m = new StructuralModel();
        var wood = new Material("C30", 1.45e7, 6) { Kind = MaterialKind.Timber };
        var s = new Section("6x16", 0.0096, 2e-5, 2e-5, 1e-6);
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 3, 0, 0);
        var c = m.AddNode(3, 3, 0, 2);
        m.AddMember(new Member(1, a, b, s, wood));
        m.AddMember(new Member(2, b, c, s, wood));
        m.TimberBuiltUps = [builtUp ?? new MemberTimberBuiltUp(1, TimberBuiltUpKind.Beam, [new(0.15, 0.05), new(0.05, 0.20)], Nail) { SpacingMin = 0.05, SpacingMax = 0.15 }];
        m.TimberJoints = [joint ?? new TimberJoint(1, 2, [2, 1], TimberJointKind.Dowel) { Fastener = Nail, Count = 8, ShearPlanes = 2, T1 = 0.03, T2 = 0.06 }];
        return m;
    }

    [Fact]
    public void BuiltUpsAndJointsRoundTrip()
    {
        var column = new MemberTimberBuiltUp(2, TimberBuiltUpKind.SpacedColumn, [new(0.06, 0.16)], new(TimberFastenerType.Bolt, 0.012, 400e3))
            { Pieces = 2, Gap = 0.06, SpacerSpacing = 0.8, Interposed = true };
        var notch = new TimberJoint(2, 2, [2, 1], TimberJointKind.Notch) { Depth = 0.04, Heel = 0.2 };
        var m = Model();
        m.TimberBuiltUps = [.. m.TimberBuiltUps, column];
        m.TimberJoints = [.. m.TimberJoints, notch];

        var back = ModelFile.FromJson(ModelFile.ToJson(m), out var migration);
        Assert.Null(migration);
        Assert.Equal(m.TimberBuiltUps, back.TimberBuiltUps);
        Assert.Equal(m.TimberJoints, back.TimberJoints);

        // Sem madeira, nada vai para o arquivo, e o formato 39 abre sem as listas.
        var bare = Model();
        bare.TimberBuiltUps = [];
        bare.TimberJoints = [];
        var json = ModelFile.ToJson(bare);
        Assert.DoesNotContain("timber", json);
        var old = JsonNode.Parse(json)!.AsObject();
        old["format"] = 39;
        Assert.Empty(ModelFile.FromJson(old.ToJsonString()).TimberJoints);
    }

    [Fact]
    public void EntriesOfDeletedMembersAreDroppedOnSave()
    {
        var m = Model();
        m.RemoveMember(1);
        var back = ModelFile.FromJson(ModelFile.ToJson(m));
        Assert.Empty(back.TimberBuiltUps);
        Assert.Empty(back.TimberJoints);
    }

    public static TheoryData<string, string> Bad => new()
    {
        { """{"member":1,"kind":"Beam","layers":[{"b":0.15,"h":0.05}],"fastener":{"type":"Nail","diameter":0.0044,"fu":600000}}""", "2 ou 3 camadas" },
        { """{"member":1,"kind":"SpacedColumn","layers":[{"b":0.06,"h":0.16}],"fastener":{"type":"Bolt","diameter":0.012,"fu":400000}}""", "2 ou 3 peças" },
        { """{"member":1,"kind":"Beam","layers":[{"b":0.15,"h":0.05},{"b":0.05,"h":0.2}],"fastener":{"type":"Nail","diameter":0,"fu":600000}}""", "diâmetro e f_u" },
        { """{"member":9,"kind":"Beam","layers":[{"b":0.15,"h":0.05},{"b":0.05,"h":0.2}],"fastener":{"type":"Glued","diameter":0,"fu":0}}""", "barra 9 não existe" },
    };

    [Theory]
    [MemberData(nameof(Bad))]
    public void BadBuiltUpIsRefused(string entry, string message)
    {
        var json = JsonNode.Parse(ModelFile.ToJson(Model()))!.AsObject();
        json["timberBuiltUps"] = new JsonArray(JsonNode.Parse(entry));
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.ToJsonString()));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void BadJointsAreRefused()
    {
        string Error(TimberJoint j) => Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(ModelFile.ToJson(Model(joint: j)))).Message;
        Assert.Contains("t1 e t2", Error(new TimberJoint(1, 2, [2, 1], TimberJointKind.Dowel) { Fastener = Nail, Count = 4, ShearPlanes = 2, T1 = 0.03 }));
        Assert.Contains("dente", Error(new TimberJoint(1, 2, [2, 1], TimberJointKind.Notch) { Depth = 0.04 }));
        Assert.Contains("duas barras", Error(new TimberJoint(1, 2, [2, 2], TimberJointKind.Notch) { Depth = 0.04, Heel = 0.2 }));
        var twice = Model();
        twice.TimberJoints = [twice.TimberJoints[0], twice.TimberJoints[0]];
        Assert.Contains("repetida", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(ModelFile.ToJson(twice))).Message);
    }
}
