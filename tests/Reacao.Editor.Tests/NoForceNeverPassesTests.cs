using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Nenhuma verificação pode responder "atende" sem ter recebido o esforço do elemento. As verificações são achadas por
// reflexão: todo método público (modelo, resultado) ou (modelo, esforços) e todo IMemberDesigner, de modo que uma nova entra
// sozinha. O resultado dado a elas é o de outro modelo com as mesmas combinações: existe ELU calculada, mas nada dos
// elementos do documento. Com o resultado certo, cada verificação tem de aprovar algum elemento dos modelos daqui; se uma nova
// não aprovar nenhum, falta aqui um modelo que ela alcance.
public sealed class NoForceNeverPassesTests
{
    private static StructuralModel Example(string name, [CallerFilePath] string here = "") =>
        ModelFile.Load(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", name));

    private static IEnumerable<StructuralModel> Models()
    {
        yield return ProjectMemorialTests.Building();
        yield return PunchingColumnsTests.Slab(true, true, false, 100);
        yield return DeckSlabChecksTests.Deck();
        yield return PileGroupChecksTests.Raft(1.0, 400).Model;
        var prestressed = PrestressDesignMemorialTests.Slab();
        prestressed.AddCombination(new LoadCombination("QP", [(prestressed.LoadCases.Single(c => c.Name == "Q"), 0.3)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        yield return prestressed;
        yield return SlabChecksTests.RibbedOneWay();
        yield return WallDesignTests.Wall(0.25).Model;
        var (wall, loaded) = WallDesignTests.Wall(0.15, top: 40, water: false);
        wall.StripFootings = [StripFootingChecks.Size(wall, loaded, new StripFooting(1, 0.15, 6, 1, 0.3, 0.05, 25_000, 150) { Wall = 1 })!];
        yield return wall;

        // Solo fraco: a sapata não passa, para o ajuste automático ter o que propor.
        var small = ProjectMemorialTests.Building();
        small.Foundations = [.. small.Foundations.Select(f => f with { SoilPressure = 30 })];
        yield return small;

        yield return Timber();
        yield return TubeTruss();
        yield return SoilRaftTests.Footing();

        var shed = Example("galpao-20x18.reacao");
        // Uma ligação de cada tipo, com as medidas iniciais: a verificação delas é o que pesa.
        shed.Connections = [.. ConnectionGenerator.GeneratePreferred(shed, new ConnectionPreference(), splices: true).Connections
            .DistinctBy(c => (c.GetType(), (c as GenericConnection)?.Template))];
        Assert.True(shed.Connections.Count > 3);
        yield return shed;
    }

    private static StructuralModel Timber()
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 3, 0, 0);
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [true, true, true, false, false, false]));
        const double w = 0.06, h = 0.16;
        m.AddMember(new Member(1, a, b, new Section("6x16", w * h, w * h * h * h / 12, h * w * w * w / 12, 1e-5) { Bounds = new SectionBounds(-w / 2, w / 2, -h / 2, h / 2) },
            new Material("C24", 11e6, 4.2, 0.69e6) { Kind = MaterialKind.Timber }) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var q = m.AddLoadCase(new LoadCase("Q"));
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -0.3));
        m.AddCombination("ELU", (q, 1.4));
        m.AddCombination("ELS", (q, 1.0));
        return m;
    }

    // Warren de tubos soldados, 8 m em 4 painéis com 1,5 m de altura, biapoiada.
    private static StructuralModel TubeTruss()
    {
        static Section Tube(string name) => ProfileCatalogs.FindAll(name)[0].ToCoreSection();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var m = ModelBridge.ToModel(GeneratorEdits.Truss(new Scene.Vec3(0, 0, 0), TrussPattern.Warren, 8, 4, 1.5, 1.5, false,
            Tube("Tubo Ø 114,30 x 4,75"), Tube("Tubo Ø 60,30 x 3,00"), steel).Apply(ModelBridge.FromModel(new StructuralModel(ModelSpace.PlaneXZ))));
        var q = m.AddLoadCase(new LoadCase("Q"));
        foreach (var n in m.Nodes.Where(n => n.Z > 1))
            q.Add(new NodalLoad(n, 0, 0, -3));
        m.AddCombination("ELU", (q, 1.4));
        return m;
    }

    private static ResultSet Run(StructuralModel m) => AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

    /// <summary>Resultado sem nenhum elemento do modelo: uma viga com números que ele não usa e as combinações dele.</summary>
    private static ResultSet Foreign(StructuralModel of)
    {
        var m = new StructuralModel();
        var a = m.AddNode(900_001, 0, 0, 0);
        var b = m.AddNode(900_002, 5, 0, 0);
        m.AddSupport(new Support(a, [true, true, true, true, true, true]));
        m.AddMember(new Member(900_001, a, b, new Section("s", 0.01, 1e-4, 1e-4, 1e-4), new Material("aço", 2e8, 0, 7.7e7)));
        var q = m.AddLoadCase(new LoadCase("Q"));
        q.Add(new NodalLoad(b, 0, 0, -1));
        foreach (var c in of.Combinations.DistinctBy(c => (c.Kind, c.Name.StartsWith("ELS", StringComparison.Ordinal))))
            m.AddCombination(new LoadCombination(c.Name, [(q, 1.0)]) { Kind = c.Kind });
        return Run(m);
    }

    private static IEnumerable<(string Name, Func<StructuralModel, ResultSet, object?> Run)> Checks()
    {
        foreach (var type in new[] { typeof(SlabChecks), typeof(ConnectionChecks), typeof(SteelMemberDesigner) }.SelectMany(t => t.Assembly.GetExportedTypes()))
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                var p = method.GetParameters();
                if (p.Length < 2 || p[0].ParameterType != typeof(StructuralModel) || p.Skip(2).Any(x => !x.HasDefaultValue) || !Judges(method.ReturnType))
                    continue;
                var forces = p[1].ParameterType == typeof(IDesignForces);
                if (forces || p[1].ParameterType == typeof(ResultSet))
                    yield return ($"{type.Name}.{method.Name}", (m, set) => method.Invoke(null, BindingFlags.OptionalParamBinding, null,
                        [m, forces ? new ResultDesignForces(set) : set, .. p.Skip(2).Select(_ => Type.Missing)], null));
            }

            if (typeof(IMemberDesigner).IsAssignableFrom(type) && type is { IsClass: true, IsAbstract: false })
            {
                var make = type.GetConstructors().OrderBy(c => c.GetParameters().Length).First();
                yield return (type.Name, (m, set) => ((IMemberDesigner)make.Invoke(make.GetParameters().Select(x => x.HasDefaultValue ? x.DefaultValue : null).ToArray()))
                    .Check(m, new ResultDesignForces(set)));
            }
        }
    }

    // O veredito de uma linha de resultado: a própria linha ou o resultado que ela leva.
    private static bool Judges(Type t) => typeof(IEnumerable).IsAssignableFrom(t) && t.IsGenericType && Verdict(t.GetGenericArguments()[^1]) is not null;

    private static Func<object, bool>? Verdict(Type t)
    {
        if (t == typeof(MemberCheckResult))
            return r => ((MemberCheckResult)r).Status == CheckStatus.Ok;
        if (t == typeof(ConnectionCheckResult))
            return r => ((ConnectionCheckResult)r) is { Problem: null, Trail.Verdict.Ok: true };
        if (t.GetProperty("Trail") is { } trail && trail.PropertyType == typeof(CalcStep))
            return r => trail.GetValue(r) is CalcStep { Verdict.Ok: true };
        if (t.GetProperty("Ok") is { } ok && ok.PropertyType == typeof(bool))
            return r => (bool)ok.GetValue(r)!;
        return t.GetProperties().FirstOrDefault(x => x.PropertyType == typeof(MemberCheckResult)) is { } inner
            ? r => inner.GetValue(r) is MemberCheckResult { Status: CheckStatus.Ok } : null;
    }

    private static List<object> Passing(object? rows) =>
        rows is IEnumerable e ? [.. e.Cast<object>().Where(r => Verdict(r.GetType())!(r))] : [];

    [Fact]
    public void A_check_without_the_forces_of_the_element_never_passes()
    {
        var models = Models().Select(m => (Model: m, Real: Run(m), Foreign: Foreign(m))).ToList();
        var wrong = new List<string>();
        foreach (var (name, check) in Checks())
        {
            var reached = false;
            foreach (var (model, real, foreign) in models)
            {
                reached |= Passing(check(model, real)).Count > 0;
                try { wrong.AddRange(Passing(check(model, foreign)).Take(1).Select(r => $"{name}: atende sem esforço: {r}")); }
                catch (Exception e) { wrong.Add($"{name}: exceção {e.InnerException}"); }
            }

            if (!reached)
                wrong.Add($"{name}: nenhum modelo daqui passa por ela com o resultado certo");
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Select(w => w[..Math.Min(w.Length, 600)])));
    }
}
