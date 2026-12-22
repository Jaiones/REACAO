using Reacao.Catalogs;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Torção com empenamento de perfil I (<see cref="WarpingTorsion"/> e <see cref="Member.WarpingFactor"/>) contra o perfil
/// inteiro em cascas no OpenSees: mesas e alma, sem nenhuma hipótese de Vlasov. O torque entra como um par de forças
/// horizontais nas mesas; σ_w sai do alongamento da borda da mesa.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class WarpingTorsionBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private const int Across = 8, Along = 120;

    [Theory]
    [InlineData(0.30, 0.20, 0.0125, 0.008, 6.0)] // λL ≈ 3,5: empenamento e torção pura dividem o torque
    [InlineData(0.50, 0.20, 0.0095, 0.0063, 5.0)] // λL ≈ 1,4: manda o empenamento
    [InlineData(0.20, 0.20, 0.0190, 0.0125, 8.0)] // λL ≈ 11: manda a torção pura
    public async Task Perfil_I_em_cascas(double d, double bf, double tf, double tw, double length)
    {
        var steel = new SteelGrade(250e3);
        var section = ISection.Welded3Plates(d, bf, tf, tw);
        foreach (var load in Enum.GetValues<TorsionLoad>())
        foreach (var ends in Enum.GetValues<WarpingEnds>())
        {
            var torque = load == TorsionLoad.Uniform ? 1.0 : length / 2;
            var (model, torsion, top, bottom, edge) = Beam(section, steel, length, load, torque, ends);
            var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(torsion) }, tolerance: 1e-2);
            Assert.True(report.Agrees);
            var u = opensees.Results.Statics.Single().Displacements;
            double Rotation(int i) => (u[top[i].Id].Uy - u[bottom[i].Id].Uy) / section.Ho;
            // Tensão no meio de cada elemento da borda, levada à seção pela parábola dos três elementos vizinhos.
            double Stress(int i) => steel.E * (u[edge[i + 1].Id].Ux - u[edge[i].Id].Ux) * Along / length;
            double At(int first, int step) => Math.Abs(15 * Stress(first) - 10 * Stress(first + step) + 3 * Stress(first + 2 * step)) / 8;

            var expected = WarpingTorsion.ISection(section, steel, length, load, torque, ends);
            var rotation = Math.Abs(Rotation(Along / 2));
            var stress = Math.Max(At(0, 1), At(Along / 2, 1));
            Output.WriteLine($"λL = {expected.Lambda * length:F1}, {load}, {ends}: θ {1000 * expected.Rotation:F3} × {1000 * rotation:F3} mrad ({expected.Rotation / rotation - 1:P1}), σ_w {expected.WarpingNormal / 1000:F2} × {stress / 1000:F2} MPa ({expected.WarpingNormal / stress - 1:P1})");
            // As cascas também deformam as mesas por cortante e perdem a ponta das chapas na torção pura: giram um pouco mais.
            Assert.InRange(expected.Rotation / rotation, 0.96, 1.0);
            Assert.InRange(expected.WarpingNormal / stress, 0.94, 1.0);
            if (load == TorsionLoad.Uniform)
            {
                continue;
            }

            // Pela simetria, a metade do vão é uma barra com torque constante T/2 e empenamento impedido no meio.
            var bar = new Member(1, new Node(1, 0, 0, 0), new Node(2, length / 2, 0, 0), new Section("I", section.Area, section.Ix, section.Iy, section.J, WarpingConstant: section.Cw), new Material("aço", steel.E, ShearModulus: steel.G))
            {
                WarpingRestraint = ends == WarpingEnds.Free ? WarpingRestraint.End : WarpingRestraint.Both,
            };
            var twist = torque / 2 * (length / 2) / (steel.G * section.J * Member.WarpingFactor(bar, length / 2));
            Assert.Equal(1, twist / expected.Rotation, 1e-9);
        }
    }

    /// <summary>
    /// Torção combinada com flexão, sem exemplo publicado (pedido da frente Normas): CS 200 x 50 de 6 m biapoiado, com
    /// P = 40 kN e T = 4 kN·m no meio do vão, pontas livres para empenar. A tensão normal da verificação por tensões da
    /// barra (5.5.2.3: M/W + σ_w pelo limite superior T_máx·W_n/(λ·C_w)) tem de cobrir a da borda da mesa nas cascas, que
    /// somam flexão e empenamento sem nenhuma hipótese de Vlasov.
    /// </summary>
    [Fact]
    public async Task Torcao_com_flexao_na_verificacao_cobre_as_cascas()
    {
        var steel = new SteelGrade(250e3);
        var catalog = Reacao.Catalogs.Profiles.ProfileCatalogs.Nbr5884.TryFind("CS 200 x 50", out var cs) ? cs : throw new InvalidOperationException();
        var section = ISection.Welded3Plates(0.200, 0.200, 0.0125, 0.008);
        const double length = 6, force = 40, torque = 4;
        var shell = 0.0;
        // Só uma borda da mesa de cima é lida: o sinal de P alterna para que flexão e empenamento se somem numa das rodadas.
        foreach (var sign in new[] { 1, -1 })
        {
            var (model, load, top, _, edge) = Beam(section, steel, length, TorsionLoad.Midspan, torque, WarpingEnds.Free);
            load.Add(new NodalLoad(top[Along / 2], Fz: -sign * force));
            var (_, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, tolerance: 1e-2);
            var u = opensees.Results.Statics.Single().Displacements;
            double Stress(int i) => steel.E * (u[edge[i + 1].Id].Ux - u[edge[i].Id].Ux) * Along / length;
            // Do meio do vão para fora, pela parábola dos três elementos vizinhos dos dois lados.
            double At(int first, int step) => Math.Abs(15 * Stress(first) - 10 * Stress(first + step) + 3 * Stress(first + 2 * step)) / 8;
            shell = Math.Max(shell, Math.Max(At(Along / 2, 1), At(Along / 2 - 1, -1)));
        }

        // A mesma barra na verificação, com os esforços do meio do vão (M = P·L/4, T interno = T/2).
        var bar = new StructuralModel();
        bar.AddMember(new Member(1, bar.AddNode(1, 0, 0, 0), bar.AddNode(2, length, 0, 0), catalog.ToCoreSection(), Reacao.Catalogs.Materials.SteelGrades.MR250.ToCoreMaterial()));
        var forces = new MidspanForces([new(length / 2, 0, 0, force / 2, torque / 2, force * length / 4, 0)]);
        var check = Assert.Single(new Reacao.Codes.Design.SteelMemberDesigner().Check(bar, forces, cancellationToken: Token)).Checks.Single(c => c.Id == "nbr8800.torcao");
        var design = check.Trail!.Find("nbr8800.torcao.tensoes")!.Symbols.Single(x => x.Name == "σ_Sd").Value;
        Output.WriteLine($"σ da verificação {design / 1000:F1} MPa × cascas {shell / 1000:F1} MPa ({design / shell - 1:P1})");
        // A verificação usa W da fibra externa (d/2) e o limite superior do bimomento; as cascas, a superfície média (h_o/2).
        Assert.InRange(design / shell, 1.0, 1.10);
    }

    private sealed class MidspanForces(Reacao.Codes.Design.SectionForces[] stations) : Reacao.Codes.Design.IDesignForces
    {
        public IReadOnlyList<Reacao.Codes.Design.DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<Reacao.Codes.Design.SectionForces> Stations(int memberId, string combination) => stations;
    }

    /// <summary>
    /// Vão com as pontas apoiadas à torção: a alma presa de lado nas duas mesas e as mesas sem girar. Com o empenamento
    /// impedido, nenhum ponto da seção da ponta anda ao longo da barra.
    /// </summary>
    private static (StructuralModel Model, LoadCase Load, Node[] Top, Node[] Bottom, Node[] Edge) Beam(ISection s, SteelGrade steel, double length, TorsionLoad load, double torque, WarpingEnds ends)
    {
        var model = new StructuralModel();
        var material = new Material("aço", steel.E, ShearModulus: steel.G);
        var torsion = model.AddLoadCase(new LoadCase("T"));
        var id = 0;
        // Contorno da seção: mesa de baixo, mesa de cima e os nós internos da alma.
        var flange = new Node[2, Across + 1, Along + 1];
        var web = new Node[Across + 1, Along + 1];
        for (var i = 0; i <= Along; i++)
        {
            var x = length * i / Along;
            for (var j = 0; j <= Across; j++)
            {
                var y = s.Bf * (j / (double)Across - 0.5);
                flange[0, j, i] = model.AddNode(++id, x, y, 0);
                flange[1, j, i] = model.AddNode(++id, x, y, s.Ho);
            }

            (web[0, i], web[Across, i]) = (flange[0, Across / 2, i], flange[1, Across / 2, i]);
            for (var k = 1; k < Across; k++)
            {
                web[k, i] = model.AddNode(++id, x, 0, s.Ho * k / Across);
            }

            var share = load == TorsionLoad.Uniform ? torque * length / Along * (i is 0 or Along ? 0.5 : 1) : i == Along / 2 ? torque : 0;
            if (share > 0)
            {
                torsion.Add(new NodalLoad(web[Across, i], Fy: -share / s.Ho));
                torsion.Add(new NodalLoad(web[0, i], Fy: share / s.Ho));
            }
        }

        var shell = 0;
        for (var i = 0; i < Along; i++)
        for (var j = 0; j < Across; j++)
        {
            model.AddShell(new ShellElement(++shell, flange[0, j, i], flange[0, j, i + 1], flange[0, j + 1, i + 1], flange[0, j + 1, i], s.Tf, material));
            model.AddShell(new ShellElement(++shell, flange[1, j, i], flange[1, j, i + 1], flange[1, j + 1, i + 1], flange[1, j + 1, i], s.Tf, material));
            model.AddShell(new ShellElement(++shell, web[j, i], web[j, i + 1], web[j + 1, i + 1], web[j + 1, i], s.Tw, material));
        }

        foreach (var i in new[] { 0, Along })
        {
            var held = ends == WarpingEnds.Fixed;
            for (var j = 0; j <= Across; j++)
            {
                var centre = j == Across / 2;
                foreach (var f in new[] { 0, 1 })
                {
                    model.AddSupport(new Support(flange[f, j, i], new[] { held, centre, true, false, false, false }));
                }

                if (j is > 0 and < Across && (held || (i == 0 && centre)))
                {
                    model.AddSupport(new Support(web[j, i], new[] { true, false, false, false, false, false }));
                }
            }
        }

        Node[] Line(int f, int j) => Enumerable.Range(0, Along + 1).Select(i => flange[f, j, i]).ToArray();
        return (model, torsion, Line(1, Across / 2), Line(0, Across / 2), Line(1, 0));
    }
}
