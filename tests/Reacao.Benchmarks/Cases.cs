using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;

namespace Reacao.Benchmarks;

/// <summary>Uma grandeza conferida: o valor de referência publicado e como lê-lo nos resultados de um motor.</summary>
public sealed record Check(string Quantity, double Reference, Func<EngineResults, double> Read, double Tolerance);

/// <summary>
/// Um caso de referência: o modelo, as análises e as grandezas. A fonte cita autor, edição, exemplo e página; só os
/// números de referência entram aqui, nunca o texto da fonte.
/// </summary>
public sealed record BenchmarkCase(string Id, string Source, string Description, Func<(StructuralModel Model, EngineAnalysis[] Analyses)> Build,
    IReadOnlyList<Check> Checks);

/// <summary>
/// Os casos do pacote. Os modelos repetem os dos testes do motor (tests/Reacao.Solver.Tests), que citam a mesma fonte;
/// a tolerância de cada grandeza é a do arredondamento publicado. Unidades as da fonte (o núcleo não converte).
/// </summary>
public static class Cases
{
    private static NodeDisplacement U(EngineResults r, int node) => r.Statics[0].Displacements[node];
    private static SupportReaction R(EngineResults r, int node) => r.Statics[0].Reactions[node];
    private static MemberEndForces F(EngineResults r, int member) => r.Statics[0].EndForces[member];

    // Aço e seção plana de referência dos testes do Hibbeler (kN e m).
    private const double E = 200e6, A = 1e-2, I = 1e-4, EA = E * A, EI = E * I;
    private static readonly Material Steel = new("Aço", E);
    private static readonly Section Plane = Section.Plane("Referência", A, I);

    public static IReadOnlyList<BenchmarkCase> All { get; } =
    [
        new("Hibbeler 14.3", "Hibbeler, Análise das Estruturas, 8ª ed., Exemplo 14.3, p. 414–415", "Treliça plana de dois membros",
            () =>
            {
                var m = StructuralModel.Plane();
                var n1 = m.AddPlaneNode(1, 3, 4);
                var n2 = m.AddPlaneNode(2, 0, 0);
                var n3 = m.AddPlaneNode(3, 3, 0);
                m.AddMember(new Member(1, n2, n3, Plane, Steel, MemberBehavior.Truss));
                m.AddMember(new Member(2, n2, n1, Plane, Steel, MemberBehavior.Truss));
                m.AddSupport(Support.Pinned(n1));
                m.AddSupport(Support.Pinned(n3));
                var lc = m.AddLoadCase(new LoadCase("14.3").Add(new NodalLoad(n2, Fz: -2)));
                return (m, [new StaticAnalysis(lc)]);
            },
            [
                new("Ux do nó 2 (m)", 4.505 / EA, r => U(r, 2).Ux, 2e-3),
                new("Uz do nó 2 (m)", -19.003 / EA, r => U(r, 2).Uz, 2e-3),
                new("Normal da barra 2 (kN)", 2.5, r => F(r, 2).FxJ, 1e-6),
                new("Reação Fx no nó 1 (kN)", 1.5, r => R(r, 1).Fx, 1e-6),
                new("Reação Fz no nó 1 (kN)", 2.0, r => R(r, 1).Fz, 1e-6),
            ]),

        new("Hibbeler 15.1", "Hibbeler, Análise das Estruturas, 8ª ed., Exemplo 15.1, p. 435–436", "Viga com balanço",
            () =>
            {
                var m = StructuralModel.Plane();
                var n1 = m.AddPlaneNode(1, 0, 0);
                var n2 = m.AddPlaneNode(2, 2, 0);
                var n3 = m.AddPlaneNode(3, 4, 0);
                m.AddMember(new Member(1, n1, n2, Plane, Steel));
                m.AddMember(new Member(2, n2, n3, Plane, Steel));
                m.AddSupport(Support.Pinned(n1));
                m.AddSupport(Support.RollerZ(n2));
                var lc = m.AddLoadCase(new LoadCase("15.1").Add(new NodalLoad(n3, Fz: -5)));
                return (m, [new StaticAnalysis(lc)]);
            },
            [
                // O livro usa rotação anti-horária positiva; no plano XZ do Reação é −Ry.
                new("Flecha na ponta (m)", -26.67 / EI, r => U(r, 3).Uz, 3e-4),
                new("Rotação na ponta (rad)", -16.67 / EI, r => -U(r, 3).Ry, 3e-4),
                new("Rotação no apoio do meio (rad)", -6.67 / EI, r => -U(r, 2).Ry, 6e-4),
                new("Reação no apoio do meio (kN)", 10, r => R(r, 2).Fz, 1e-6),
            ]),

        new("Hibbeler 15.4", "Hibbeler, Análise das Estruturas, 8ª ed., Exemplo 15.4, p. 440–441", "Viga contínua engastada",
            () =>
            {
                var mat = new Material("15.4", 200e6);
                var sec = Section.Plane("15.4", 1e-2, 216e-6);
                var m = StructuralModel.Plane();
                var a = m.AddPlaneNode(1, 0, 0);
                var b = m.AddPlaneNode(2, 6, 0);
                var c = m.AddPlaneNode(3, 8, 0);
                var ab = m.AddMember(new Member(1, a, b, sec, mat));
                var bc = m.AddMember(new Member(2, b, c, sec, mat));
                m.AddSupport(Support.Fixed(a));
                m.AddSupport(Support.RollerZ(b));
                m.AddSupport(Support.RollerZ(c));
                var lc = m.AddLoadCase(new LoadCase("15.4")
                    .Add(new MemberUniformLoad(ab, LoadDirection.GlobalZ, -32))
                    .Add(new MemberPointLoad(bc, LoadDirection.GlobalZ, -48, 1)));
                return (m, [new StaticAnalysis(lc)]);
            },
            [
                new("Rotação em B (rad)", 0.8333e-3, r => -U(r, 2).Ry, 2e-4),
                new("Rotação em C (rad)", -0.2778e-3, r => -U(r, 3).Ry, 2e-4),
                new("Momento no engaste A (kN·m)", 108, r => Math.Abs(R(r, 1).My), 1e-6),
            ]),

        new("Logan 5.8", "Logan, A First Course in the Finite Element Method, 4ª ed., Exemplo 5.8, p. 261–268", "Pórtico espacial de três barras (kip e in)",
            () =>
            {
                var mat = new Material("Logan 5.8", 30000, 0, 10000);
                var sec = new Section("Logan 5.8", 10, 100, 100, 50);
                var m = new StructuralModel();
                var n1 = m.AddNode(1, 0, 0, 0);
                var n2 = m.AddNode(2, -100, 0, 0);
                var n3 = m.AddNode(3, 0, 0, -100);
                var n4 = m.AddNode(4, 0, -100, 0);
                m.AddMember(new Member(1, n2, n1, sec, mat));
                m.AddMember(new Member(2, n3, n1, sec, mat));
                m.AddMember(new Member(3, n4, n1, sec, mat));
                m.AddSupport(Support.Fixed(n2));
                m.AddSupport(Support.Fixed(n3));
                m.AddSupport(Support.Fixed(n4));
                var lc = m.AddLoadCase(new LoadCase("5.8").Add(new NodalLoad(n1, Fy: -50, Mx: -1000)));
                return (m, [new StaticAnalysis(lc)]);
            },
            [
                new("Ux do nó 1 (in)", 7.098e-5, r => U(r, 1).Ux, 1e-3),
                new("Uy do nó 1 (in)", -0.014, r => U(r, 1).Uy, 1e-3),
                new("Uz do nó 1 (in)", -2.352e-3, r => U(r, 1).Uz, 1e-3),
                new("Rx do nó 1 (rad)", -3.996e-3, r => U(r, 1).Rx, 1e-3),
                new("Ry do nó 1 (rad)", 1.78e-5, r => U(r, 1).Ry, 1e-3),
                new("Rz do nó 1 (rad)", -1.033e-4, r => U(r, 1).Rz, 1e-3),
                new("Mz no início da barra 2 (kip·in)", 264.957, r => F(r, 2).MzI, 1e-3),
                new("My no início da barra 3 (kip·in)", 235.532, r => F(r, 3).MyI, 1e-3),
            ]),

        new("AFNOR SSLL01", "AFNOR, Guide de validation des progiciels de calcul de structures (1990), SSLL01; valores no manual de verificação do Robot (2025), p. 6",
            "Viga biengastada com cargas variadas (N e m)",
            () =>
            {
                var mat = new Material("SSLL01", 2.1e11);
                var sec = Section.Plane("SSLL01", 1e-3, 1.7e-8);
                var m = StructuralModel.Plane();
                var a = m.AddPlaneNode(1, 0, 0);
                var g = m.AddPlaneNode(3, 0.5, 0);
                var b = m.AddPlaneNode(2, 1, 0);
                var m1 = m.AddMember(new Member(1, a, g, sec, mat));
                var m2 = m.AddMember(new Member(2, g, b, sec, mat));
                m.AddSupport(Support.Fixed(a));
                m.AddSupport(Support.Fixed(b));
                var lc = m.AddLoadCase(new LoadCase("SSLL01")
                    .Add(new MemberUniformLoad(m1, LoadDirection.GlobalZ, -24000))
                    .Add(new MemberUniformLoad(m2, LoadDirection.GlobalZ, -24000))
                    .Add(new MemberPointLoad(m1, LoadDirection.GlobalX, 30000, 0.3))
                    .Add(new MemberPointMoment(m1, LoadDirection.GlobalY, 3000, 0.3))
                    .Add(new MemberPointLoad(m2, LoadDirection.GlobalX, 10000, 0.2))
                    .Add(new MemberPointLoad(m2, LoadDirection.GlobalZ, -20000, 0.2)));
                return (m, [new StaticAnalysis(lc)]);
            },
            [
                new("Flecha no meio (m)", -4.90196e-2, r => U(r, 3).Uz, 1e-6),
                new("Reação horizontal à esquerda (N)", -24000, r => R(r, 1).Fx, 1e-6),
            ]),

        new("AFNOR SSLL09", "AFNOR, Guide de validation des progiciels de calcul de structures (1990), SSLL09; valores no manual de verificação do Robot (2025), p. 15",
            "Treliça de duas barras (N e m)",
            () =>
            {
                var mat = new Material("SSLL09", 2.1e11);
                var sec = Section.Plane("SSLL09", 3e-4, 0);
                var half = 4.5 * Math.Cos(Math.PI / 6);
                var m = StructuralModel.Plane();
                var n1 = m.AddPlaneNode(1, 0, 0);
                var n2 = m.AddPlaneNode(2, 2 * half, 0);
                var n3 = m.AddPlaneNode(3, half, -2.25);
                m.AddMember(new Member(1, n1, n3, sec, mat, MemberBehavior.Truss));
                m.AddMember(new Member(2, n2, n3, sec, mat, MemberBehavior.Truss));
                m.AddSupport(Support.Pinned(n1));
                m.AddSupport(Support.Pinned(n2));
                var lc = m.AddLoadCase(new LoadCase("SSLL09").Add(new NodalLoad(n3, Fz: -21000)));
                return (m, [new StaticAnalysis(lc)]);
            },
            [
                new("Flecha do nó 3 (m)", -3.000e-3, r => U(r, 3).Uz, 1e-6),
                new("Normal da barra 1 (N)", 21000, r => F(r, 1).FxJ, 1e-6),
            ]),

        new("AFNOR SSLL11", "AFNOR, Guide de validation des progiciels de calcul de structures (1990), SSLL11; valores no manual de verificação do Robot (2025), p. 17",
            "Treliça de quatro barras (N e m)",
            () =>
            {
                var mat = new Material("SSLL11", 1.962e11);
                Section Bar(double area) => Section.Plane($"A = {area}", area, 0);
                var m = StructuralModel.Plane();
                var n1 = m.AddPlaneNode(1, 0, 0);
                var n2 = m.AddPlaneNode(2, 1, 0);
                var n3 = m.AddPlaneNode(3, 0.5, 0.5);
                var n4 = m.AddPlaneNode(4, 2, 1);
                m.AddMember(new Member(1, n1, n3, Bar(2e-4), mat, MemberBehavior.Truss));
                m.AddMember(new Member(2, n3, n2, Bar(2e-4), mat, MemberBehavior.Truss));
                m.AddMember(new Member(3, n2, n4, Bar(1e-4), mat, MemberBehavior.Truss));
                m.AddMember(new Member(4, n3, n4, Bar(1e-4), mat, MemberBehavior.Truss));
                m.AddSupport(Support.Pinned(n1));
                m.AddSupport(Support.Pinned(n2));
                var lc = m.AddLoadCase(new LoadCase("SSLL11").Add(new NodalLoad(n4, Fz: -9810)));
                return (m, [new StaticAnalysis(lc)]);
            },
            [
                new("Ux do nó 3 (m)", 0.26517e-3, r => U(r, 3).Ux, 2e-5),
                new("Uz do nó 3 (m)", 0.08839e-3, r => U(r, 3).Uz, 2e-5),
                new("Ux do nó 4 (m)", 3.47902e-3, r => U(r, 4).Ux, 2e-5),
                // A AFNOR publica −5,60084e-3; o Robot e o Reação dão −5,60035e-3 (0,008%, registrado no manual do Robot).
                new("Uz do nó 4 (m)", -5.60084e-3, r => U(r, 4).Uz, 1e-4),
            ]),

        new("AFNOR SSLL14", "AFNOR, Guide de validation des progiciels de calcul de structures (1990), SSLL14; valores no manual de verificação do Robot (2025), p. 20",
            "Pórtico de duas águas rotulado nos pés (N e m)",
            () =>
            {
                var mat = new Material("SSLL14", 2.1e11);
                var column = Section.Plane("Pilar", 1e3, 5e-4); // área grande: barras incompressíveis
                var rafter = Section.Plane("Água", 1e3, 2.5e-4);
                var m = StructuralModel.Plane();
                var n1 = m.AddPlaneNode(1, 0, 0);
                var n2 = m.AddPlaneNode(2, 0, 8);
                var n3 = m.AddPlaneNode(3, 10, 12);
                var n4 = m.AddPlaneNode(4, 20, 8);
                var n5 = m.AddPlaneNode(5, 20, 0);
                m.AddMember(new Member(1, n1, n2, column, mat));
                m.AddMember(new Member(2, n5, n4, column, mat));
                var left = m.AddMember(new Member(3, n2, n3, rafter, mat));
                m.AddMember(new Member(4, n3, n4, rafter, mat));
                m.AddSupport(Support.Pinned(n1));
                m.AddSupport(Support.Pinned(n5));
                var lc = m.AddLoadCase(new LoadCase("SSLL14")
                    .Add(new MemberUniformLoad(left, LoadDirection.GlobalZ, -3000, Projected: true))
                    .Add(new NodalLoad(n3, Fz: -20000))
                    .Add(new NodalLoad(n2, Fx: -10000, My: 100000)));
                return (m, [new StaticAnalysis(lc)]);
            },
            [
                new("Reação vertical à esquerda (N)", 31500, r => R(r, 1).Fz, 1e-6),
                new("Reação horizontal à esquerda (N)", 20239.4, r => R(r, 1).Fx, 1e-5),
                new("Flecha da cumeeira (m)", -0.03072, r => U(r, 3).Uz, 5e-4),
            ]),

        new("SAP2000 1-014", "Computers and Structures, Analysis Verification Examples (2016), Exemplo 1-014; referência de Clough e Penzien (1975), p. 313",
            "Cinco modos de flexão de um balanço, 10 barras, massa consistente (kip, in e s)",
            () =>
            {
                var mat = new Material("1-014", 3600, 0, 1500, MassDensity: 2.3e-7);
                var sec = new Section("12x18", 216, 5832, 2592, 1);
                var m = new StructuralModel();
                var nodes = Enumerable.Range(0, 11).Select(i => m.AddNode(i + 1, 9.6 * i, 0, 0)).ToArray();
                for (var i = 0; i < 10; i++)
                    m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat));
                m.AddSupport(Support.Fixed(nodes[0]));
                foreach (var n in nodes.Skip(1))
                    m.AddSupport(new Support(n, [true, false, false, true, false, false])); // só flexão
                return (m, [new ModalRequest(5)]);
            },
            [.. new[] { 0.038005, 0.025337, 0.006064, 0.004043, 0.002165 }.Select((t, i) =>
                new Check($"Período do modo {i + 1} (s)", t, r => r.Modals[0].Modes[i].Period, 4e-4))]),

        new("SAP2000 1-019", "Computers and Structures, Analysis Verification Examples (2016), Exemplo 1-019; referência de Timoshenko e Gere (1961), art. 2.4, p. 62–66",
            "Flambagem de pórtico de bases rotuladas, 4 barras por peça (kip e in)",
            () =>
            {
                var mat = new Material("1-019", 29000); // o cálculo manual do exemplo usa 29 000 ksi
                var sec = Section.Plane("W8X31", 9.12 * 1000, 110); // área × 1000: só flexão
                var m = StructuralModel.Plane();
                int nodeId = 0, memberId = 0;
                Node At(double x, double z) =>
                    m.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) < 1e-9 && Math.Abs(n.Z - z) < 1e-9) ?? m.AddPlaneNode(++nodeId, x, z);
                void Piece(double x1, double z1, double x2, double z2)
                {
                    for (var i = 0; i < 4; i++)
                        m.AddMember(new Member(++memberId, At(x1 + (x2 - x1) * i / 4, z1 + (z2 - z1) * i / 4),
                            At(x1 + (x2 - x1) * (i + 1) / 4, z1 + (z2 - z1) * (i + 1) / 4), sec, mat));
                }

                Piece(0, 0, 0, 144);
                Piece(144, 0, 144, 144);
                Piece(0, 144, 144, 144);
                m.AddSupport(Support.Pinned(At(0, 0)));
                m.AddSupport(Support.Pinned(At(144, 0)));
                var lc = m.AddLoadCase(new LoadCase("P").Add(new NodalLoad(At(0, 144), Fz: -1)).Add(new NodalLoad(At(144, 144), Fz: -1)));
                return (m, [new BucklingRequest(lc)]);
            },
            [new("Carga crítica (kip)", 280.185, r => r.Bucklings[0].Factors[0], 1e-4)]),
    ];
}
