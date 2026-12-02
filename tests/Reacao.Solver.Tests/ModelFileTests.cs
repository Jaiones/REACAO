using Reacao.Core.IO;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Arquivo de modelo <c>.reacao</c>: o modelo gravado e relido dá os mesmos resultados.</summary>
public class ModelFileTests
{
    private static StructuralModel Sample()
    {
        var concrete = new Material("C30", 27e6, 25, 27e6 / 2.4, 1e-5, 2.5);
        var steel = new Material("aço", 200e6, 78.5, 77e6, 1.2e-5, 7.85);
        var beam = new Section("V 20×50", 0.1, 2.08e-3, 3.3e-4, 1e-3, 0.083, 0.083);
        var haunch = new Section("V 20×80", 0.16, 8.5e-3, 5.3e-4, 2e-3);
        var column = new Section("P 30×30", 0.09, 6.75e-4, 6.75e-4, 1.14e-3, WarpingConstant: 1e-6);
        var model = new StructuralModel();
        var b = new[] { (0.0, 0.0), (6.0, 0.0), (6.0, 4.0), (0.0, 4.0) };
        var top = b.Select((c, i) => model.AddNode(i + 1, c.Item1, c.Item2, 3)).ToArray();
        var bottom = b.Select((c, i) => model.AddNode(i + 5, c.Item1, c.Item2, 0)).ToArray();
        var drop = new Vector3(0, 0, -0.31);
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, bottom[i], top[i], column, i == 0 ? steel : concrete)
            {
                RollAngle = i == 1 ? 0.3 : 0,
                Foundation = i == 2 ? new ElasticFoundation(Ky: 500, KyEnd: 100) { Contact = FoundationContact.Both } : null,
            });
            model.AddMember(new Member(i + 5, top[i], top[(i + 1) % 4], beam, concrete)
            {
                OffsetAtStart = drop,
                OffsetAtEnd = drop,
                ConnectionAtEnd = i == 0 ? new EndConnection(My: 5000) : EndConnection.Rigid,
                SectionAtEnd = i == 1 ? haunch : null,
                InertiaVariation = InertiaVariation.Cubic,
            });
        }

        model.AddMember(new Member(20, bottom[0], top[1], Section.Plane("tirante", 1e-3, 1e-8), steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddSupport(Support.Fixed(bottom[0]));
        model.AddSupport(Support.Pinned(bottom[1]));
        model.AddSupport(new Support(bottom[2], new[] { true, true, true, false, false, true }, new[] { 0, 0, 0, 800.0, 900, 0 }));
        model.AddSupport(new Support(bottom[3], new[] { true, true, true, true, true, true })
        {
            Axes = new[,] { { Math.Cos(0.4), Math.Sin(0.4), 0 }, { -Math.Sin(0.4), Math.Cos(0.4), 0 }, { 0, 0, 1.0 } },
        });

        var mesh = PanelMesher.Quadrilateral(
            model, new(0, 0, 3), new(6, 0, 3), new(6, 4, 3), new(0, 4, 3), 6, 4,
            new PanelProperties(0.12, concrete)
            {
                Orthotropy = new OrthotropicMaterial(27e6, 20e6, 0.2, 9e6, 9e6, 9e6) { ThermalExpansion2 = 2e-5 },
                MaterialDirection = new Vector3(1, 1, 0),
            });
        PanelMesher.SplitMembersAtNodes(model);
        model.AddShell(new ShellElement(900, mesh.Grid[0, 0]!, mesh.Grid[1, 0]!, bottom[0], 0.1, steel) { ThinPlate = true });

        var g = new LoadCase("g + q", includeSelfWeight: true);
        var first = model.Members.First(m => m.Id == 5);
        g.Add(new NodalLoad(top[2], Fx: 12, Mz: 3));
        g.Add(new MemberUniformLoad(first, LoadDirection.GlobalZ, -4, Projected: true));
        g.Add(new MemberDistributedLoad(first, LoadDirection.LocalZ, -1, -3, 0.1, 0.8));
        g.Add(new MemberPointLoad(first, LoadDirection.GlobalY, 2, 0.5));
        g.Add(new MemberPointMoment(first, LoadDirection.LocalY, 1.5, 0.25));
        g.Add(new MemberDistributedMoment(first, LoadDirection.LocalX, 0.2, 0.4));
        g.Add(new SupportDisplacement(bottom[1], Uz: -0.002));
        g.Add(new ShellPressure(mesh.Shells[3], -5, ShellLoadDirection.GlobalZ));
        g.Add(new ShellPressure(mesh.Shells[4], 0) { NodeValues = new[] { 1.0, 2, 3, 4 } });
        g.Add(new ShellPointLoad(mesh.Shells[0], new Vector3(0.5, 0.5, 3), new Vector3(0, 0, -7)));
        g.Add(new ShellEdgeLoad(mesh.Shells[1], 0, new Vector3(0, 0, -2)) { ForceAtEnd = new Vector3(0, 0, -6) });
        model.AddLoadCase(g);

        var t = new LoadCase("temperatura");
        t.Add(new MemberTemperatureLoad(first, 20, 0, 50, 35));
        t.Add(new MemberElongation(model.GetMember(20), -0.001));
        t.Add(new ShellTemperature(mesh.Shells[5], 15, -40));
        model.AddLoadCase(t);
        model.AddCombination("1,4 g + 1,2 T", (g, 1.4), (t, 1.2));
        var extra1 = model.AddNode(950, 3, 2, 4);
        var extra2 = model.AddNode(951, 3, 2, 5);
        model.AddMember(new Member(950, extra1, extra2, column, steel) { Modifiers = new StiffnessModifiers(BendingY: 0.4, Torsion: 0.1) });
        model.AddRigidBody("ligação", mesh.Grid[3, 2]!, extra1);
        var twin = model.AddNode(952, 3, 2, 5);
        model.AddEqualConstraint("junta", new[] { true, true, true, false, false, false }, extra2, twin);
        model.AddShell(new ShellElement(901, mesh.Grid[1, 0]!, mesh.Grid[2, 0]!, bottom[1], 0.1, steel) { Modifiers = new ShellModifiers(0.9, 0.3, 0.5) });
        return model;
    }

    [Fact]
    public void Modelo_gravado_e_relido_da_os_mesmos_resultados()
    {
        var model = Sample();
        var json = ModelFile.ToJson(model);
        var copy = ModelFile.FromJson(json);

        Assert.Equal(json, ModelFile.ToJson(copy)); // gravar de novo dá o mesmo texto
        Assert.Equal(model.Nodes.Count, copy.Nodes.Count);
        Assert.Equal(model.Members.Count, copy.Members.Count);
        Assert.Equal(model.Shells.Count, copy.Shells.Count);
        Assert.Equal(1, copy.Combinations.Count);
        Assert.Equal(1.2, copy.Combinations[0].Terms[1].Factor);
        Assert.Same(copy.LoadCases[1], copy.Combinations[0].Terms[1].Case);
        Assert.Equal(1, copy.RigidBodies.Count);
        Assert.Equal(1, copy.EqualConstraints.Count);
        for (var c = 0; c < model.LoadCases.Count; c++)
        {
            var a = LinearStaticAnalysis.Run(model, model.LoadCases[c]);
            var b = LinearStaticAnalysis.Run(copy, copy.LoadCases[c]);
            foreach (var d in a.Displacements)
            {
                var e = b.Displacement(d.NodeId);
                Near(d.Ux, e.Ux, relative: 1e-12, absolute: 1e-15);
                Near(d.Uz, e.Uz, relative: 1e-12, absolute: 1e-15);
                Near(d.Ry, e.Ry, relative: 1e-12, absolute: 1e-15);
            }

            foreach (var r in a.Reactions)
            {
                Near(r.Fz, b.Reactions.Single(x => x.NodeId == r.NodeId).Fz, relative: 1e-12, absolute: 1e-12);
            }
        }
    }

    [Fact]
    public void Arquivo_em_disco_e_erros_de_leitura()
    {
        var model = Sample();
        var path = Path.Combine(Path.GetTempPath(), $"teste-{Guid.NewGuid():N}{ModelFile.Extension}");
        try
        {
            ModelFile.Save(model, path);
            Assert.Equal(model.Members.Count, ModelFile.Load(path).Members.Count);
        }
        finally
        {
            File.Delete(path);
        }

        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson("isto não é JSON"));
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson("{}"));
        var newer = ModelFile.ToJson(new StructuralModel()).Replace($"\"format\": {ModelFile.FormatVersion}", "\"format\": 99");
        var error = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(newer));
        Assert.Contains("mais nova", error.Message);
        var broken = ModelFile.ToJson(model).Replace("\"start\": 5,", "\"start\": 5555,");
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(broken));
    }
}
