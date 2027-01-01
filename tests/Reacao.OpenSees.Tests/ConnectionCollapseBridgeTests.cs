using System.Text.Json;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;
using MemberLoad = Reacao.Connections.Model.MemberLoad;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// M_j,Rd do método dos componentes (EN 1993-1-8:2005, 6.2.7) da chapa estendida, do joelho e da cumeeira com mísula contra o
/// momento de colapso no OpenSees, com as resistências de cálculo: cascas J2 a f_y/γ_a1, parafusos elastoplásticos a F_t,Rd e
/// contato só à compressão, na malha do <see cref="ConnectionFem"/>, sem o reforço das soldas. Momento puro na ponta da viga.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class ConnectionCollapseBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private const string Script = """
        import json, sys
        import numpy as np
        import openseespy.opensees as ops

        def espelho(d, N):
            # Copia a viga e a ligação para o outro lado do pilar (x = 0) e solta as pontas dele do engaste da malha.
            pilar = np.array(sorted({n for s in d['shells'] for n in s['n'] if abs(N[n][0]) < d['half']}))
            X, de, novo = np.array([N[n] for n in pilar]), {}, max(N) + 1
            no_pilar = set(map(int, pilar))
            for n in list(N):
                q = N[n] * np.array([-1, 1, 1])
                if n in no_pilar:
                    de[n] = int(pilar[np.argmin(np.linalg.norm(X - q, axis=1))])
                else:
                    de[n], N[novo] = novo, q
                    novo += 1
            escravos = {n for r in d['rigid'] for n in r[1:]}
            d['shells'] += [dict(s, n=[de[n] for n in s['n']][::-1]) for s in d['shells'] if not set(s['n']) <= no_pilar]
            d['members'] += [dict(m, i=de[m['i']], j=de[m['j']]) for m in d['members'] if not {m['i'], m['j']} <= no_pilar]
            for r in list(d['rigid']):
                if not set(r) <= no_pilar:
                    q = [n for n in dict.fromkeys(de[n] for n in r[1:]) if n not in escravos]
                    escravos |= set(q)
                    d['rigid'].append([de[r[0]], *q])
            presos = {n for n in d['fixed']}
            d['rigid'] = [r for r in d['rigid'] if not set(r) & presos]
            d['fixed'] = []
            alturas = []
            for z in sorted({round(float(N[n][2]), 3) for n in presos}):
                N[novo] = np.array([0.0, 0.02, z])
                alturas.append((novo, [n for n in presos & no_pilar if abs(N[n][2] - z) < 2e-3]))
                novo += 1
            return de[d['end']], alturas

        def colapso(d, sinal):
            E = 200e6
            N = {int(n[0]): np.array(n[1:]) for n in d['nodes']}
            ponta2, alturas = None, []
            if d['two']:
                ponta2, alturas = espelho(d, N)
            usados = {n for s in d['shells'] for n in s['n']} | {m[k] for m in d['members'] for k in 'ij'} | {n for r in d['rigid'] for n in r}
            ops.wipe()
            ops.model('basic', '-ndm', 3, '-ndf', 6)
            for n in usados:
                ops.node(n, *map(float, N[n]))
            e, secoes, pecas = 0, {}, {}
            for s in d['shells']:
                chave = (s['t'], s['fy'])
                if chave not in secoes:
                    a = secoes[chave] = 10 * len(secoes) + 10
                    fy = s['fy'] / 1.1
                    ops.nDMaterial('J2Plasticity', a, E / 1.2, E / 2.6, fy, fy, 0.0, E / 999)
                    ops.nDMaterial('PlateFiber', a + 1, a)
                    ops.section('LayeredShell', a, 5, *([a + 1, s['t'] / 5] * 5))
                e += 1
                # Sem os modos incompatíveis: com plasticidade a condensação deles diverge.
                ops.element(*(['ASDShellQ4', e, *s['n'], secoes[chave], '-noeas'] if len(s['n']) == 4 else ['ASDShellT3', e, *s['n'], secoes[chave]]))
                p = [N[n] for n in s['n']]
                normal = np.cross(p[1] - p[0], p[2] - p[0])
                for n in s['n']:
                    pecas.setdefault(n, []).append((s['part'], normal / np.linalg.norm(normal)))
            presos = set(d['fixed'])
            # O parafuso prende só a chapa sob a cabeça, não o anel de 1,5·d do ConnectionFem, que segura a chapa a mais.
            mestres = {m[k] for m in d['members'] if m['bolt'] for k in 'ij'}
            for r in d['rigid']:
                if r[0] in mestres:
                    r[1:] = [n for n in r[1:] if np.linalg.norm(N[n] - N[r[0]]) < 0.85 * d['bolt']]
            for r in d['rigid']:
                if r[0] in presos:
                    presos |= set(r)
                else:
                    for n in r[1:]:
                        ops.rigidLink('beam', r[0], n)
            for n in presos:
                ops.fix(n, 1, 1, 1, 1, 1, 1)
            mat = 1000

            def eixos(i, j):
                v = N[j] - N[i]
                L = np.linalg.norm(v)
                v = v / L
                return v, L, np.array([0, 1.0, 0]) if abs(v[1]) < 0.9 else np.array([1.0, 0, 0])

            def contato(i, j, area):
                nonlocal e, mat
                v, L, y = eixos(i, j)
                e, mat = e + 1, mat + 1
                ops.uniaxialMaterial('Elastic', mat, 1e-6 * E * area / L, 0.0, 0.1 * E * area / L)
                ops.element('twoNodeLink', e, i, j, '-mat', mat, '-dir', 1, '-orient', *map(float, v), *map(float, y))

            pares = []
            for m in d['members']:
                i, j = m['i'], m['j']
                v, L, y = eixos(i, j)
                if m['truss']:
                    pares.append((i, j, m['a']))
                    contato(i, j, m['a'])
                elif m['bolt']:
                    e, mat = e + 1, mat + 3
                    k = E * m['a'] / L
                    ops.uniaxialMaterial('Steel01', mat, d['ft'], k, 1e-3)
                    ops.uniaxialMaterial('Elastic', mat - 1, 12 * E * m['iy'] / L ** 3)
                    ops.uniaxialMaterial('Elastic', mat - 2, E * m['iy'] / L)
                    ops.element('twoNodeLink', e, i, j, '-mat', mat, mat - 1, mat - 1, mat - 2, mat - 2, mat - 2, '-dir', 1, 2, 3, 4, 5, 6,
                                '-orient', *map(float, v), *map(float, y))
                else:
                    e += 1
                    ops.geomTransf('Linear', e, *map(float, np.cross(v, y)))
                    ops.element('elasticBeamColumn', e, i, j, m['a'], E, E / 2.6, 2 * m['iy'], m['iy'], m['iy'], e)
            for k, (centro, anel) in enumerate(alturas):
                # O resto do pilar, elástico, até o meio dos andares de 4 m, onde o momento do vento é nulo.
                meio = centro + 100000
                x, y, z = map(float, N[centro])
                ops.node(centro, x, y, z)
                ops.node(meio, x, y, d['level'] + (2.0 if k else -2.0))
                ops.fix(meio, 1, 1, 1 - k, 1, 0, 1)
                for a, b, area, inercia in [(centro, meio, 0.01, 2e-4)] + [(centro, n, 0.02, 1e-3) for n in anel]:
                    v = np.array(ops.nodeCoord(b)) - np.array(ops.nodeCoord(a))
                    e += 1
                    ops.geomTransf('Linear', e, *map(float, np.cross(v, [0, 1.0, 0] if abs(v[1]) < 0.9 * np.linalg.norm(v) else [1.0, 0, 0])))
                    ops.element('elasticBeamColumn', e, a, b, area, E, E / 2.6, inercia, inercia, inercia, e)
            # O Reação só entrega os contatos fechados na análise linear; os abertos podem fechar perto do colapso.
            i0, j0, area = pares[0]
            v, L, _ = eixos(i0, j0)
            placa = pecas[i0][0][0]
            ids = np.array(sorted(usados))
            X = np.array([N[n] for n in ids])
            ja = {i for i, _, _ in pares}
            for n in sorted(pecas):
                if n in ja or not any(q == placa and abs(normal @ v) > 0.99 for q, normal in pecas[n]):
                    continue
                w = X - N[n]
                ao_longo = w @ (v if N[n][0] * N[i0][0] > 0 else -v) if d['two'] else w @ v
                fora = np.linalg.norm(w - np.outer(ao_longo, v), axis=1)
                c = np.where((abs(ao_longo - L) < 0.3 * L) & (fora < 0.1 * L + 1e-6))[0]
                if len(c):
                    contato(n, int(ids[c[np.argmin(fora[c])]]), area)
            ponta = d['end']
            ops.timeSeries('Linear', 1)
            ops.pattern('Plain', 1, 1)
            ops.load(ponta, 0, 0, 0, 0, float(sinal), 0)
            if ponta2:
                ops.load(ponta2, 0, 0, 0, 0, float(sinal), 0)
            ops.constraints('Transformation')
            ops.numberer('RCM')
            ops.system('UmfPack')
            ops.test('NormDispIncr', 1e-5, 15)
            ops.algorithm('Newton')
            ops.analysis('Static')
            M, giro, passo = [0.0], 0.0, 2e-4
            while abs(giro) < 0.03 and passo > 1e-7:
                ops.integrator('DisplacementControl', ponta, 5, sinal * passo)
                for algoritmo in ('Newton', 'NewtonLineSearch', 'KrylovNewton'):
                    ops.algorithm(algoritmo)
                    if ops.analyze(1) == 0:
                        break
                else:
                    passo /= 4
                    continue
                M.append(ops.getTime())
                giro = ops.nodeDisp(ponta, 5)
                passo = min(1e-3, 1.3 * passo)
                if d['trace']:
                    print(giro, M[-1], flush=True)
                if len(M) > 14 and M[-1] < 1.004 * M[-6]:
                    break
            return max(M)

        """;

    [Theory]
    [InlineData("chapa estendida", 0.019, 0.020, false)]
    [InlineData("joelho com mísula", 0.025, 0.024, false)]
    [InlineData("cumeeira com mísula", 0.020, 0.020, false)]
    [InlineData("chapa estendida", 0.019, 0.020, true)]
    [InlineData("joelho com mísula", 0.025, 0.024, false, false)]
    public async Task Metodo_dos_componentes_abaixo_do_colapso(string kind, double thickness, double bolt, bool twoSided, bool topTension = true)
    {
        // Dos dois lados: pilar que segue para cima, vigas iguais e o mesmo momento de vento nas duas (β = 2 no painel da alma).
        var model = Portal(kind == "chapa estendida" ? 0 : 1, twoSided);
        var c = kind switch
        {
            "chapa estendida" => ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange, thickness, bolt),
            "joelho com mísula" => ClassicTemplates.HaunchedKnee(model, 1, 1, 1, 2, thickness, bolt),
            _ => ClassicTemplates.ApexHaunch(model, 1, 2, 2, 3, thickness, bolt),
        };
        if (twoSided)
        {
            model.Connections =
            [
                c,
                kind == "chapa estendida" ? ClassicTemplates.ExtendedEndPlate(model, 2, 1, 1, 6, SupportFace.ColumnFlange, thickness, bolt)
                : ClassicTemplates.HaunchedKnee(model, 2, 1, 1, 6, thickness, bolt),
            ];
        }

        // Momento negativo na barra traciona a mesa de cima; o M_j,Rd sai do aproveitamento.
        double Norm(GenericConnection x) => 100 / EndPlateMomentDesign.Governing(model, new Moment(topTension ? -100 : 100), x)!.Steps.Single(s => s.Id == "ligacao.momento.mj").Verdict!.Utilization;
        var norm = twoSided ? model.Connections.OfType<GenericConnection>().Min(Norm) : Norm(c);
        // Fora da mísula a viga tem só o M_pl,Rd dela (VS 450 × 51: 200 × 9,5 e 431 × 6,3): na cumeeira a ligação resiste a mais, e o
        // colapso é o da viga, que a verificação da barra confere.
        norm = Math.Min(norm, (0.2 * 0.0095 * 0.4405 + 0.0063 * 0.431 * 0.431 / 4) * 250e3 / 1.1);

        var fem = ConnectionFem.Analyze(model, c, new[] { new MemberLoad(c.SupportedMember, Vector3.Zero, new Vector3(0, topTension ? 10 : -10, 0)) }, 0.03);
        var layout = c.Operations.OfType<BoltOperation>().First().Layout;
        var bolts = fem.BoltLinks.Select(b => b.Member).ToHashSet();
        var fy = fem.Parts.ToDictionary(p => p.Part, p => p.Fy);
        var data = JsonSerializer.Serialize(new
        {
            bolt,
            two = twoSided,
            half = 0.15,
            level = 6,
            trace = false,
            ft = Nbr8800Connections.BoltTension(layout.Diameter, ConnectionMaterials.Bolt(layout.Grade)).Resistance,
            nodes = fem.Mesh.Nodes.Select(n => new[] { n.Id, n.X, n.Y, n.Z }),
            shells = fem.Mesh.Shells.Select(s => new { n = s.Nodes.Select(x => x.Id), t = s.Thickness, part = fem.ShellPart[s.Id], fy = fy[fem.ShellPart[s.Id]] }),
            members = fem.Mesh.Members.Select(m => new { i = m.Start.Id, j = m.End.Id, a = m.Section.Area, iy = m.Section.InertiaY, truss = m.Behavior == MemberBehavior.Truss, bolt = bolts.Contains(m.Id) }),
            rigid = fem.Mesh.RigidBodies.Select(b => b.Nodes.Select(n => n.Id)),
            @fixed = fem.Mesh.Supports.Select(s => s.Node.Id),
            end = fem.EndNodes[c.SupportedMember],
        });
        var script = Script.ReplaceLineEndings("\n") + $"d = json.loads(r'''{data}''')\nresultado = colapso(d, {(topTension ? 1 : -1)})\nwith open(sys.argv[1], 'w') as arquivo: json.dump([resultado], arquivo)\n";
        var run = await OpenSeesRunner.RunAsync(OpenSeesAvailability.Require(), script, cancellationToken: Token);
        Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(x => x.Message)));
        var last = JsonDocument.Parse(run.ResultJson!).RootElement[0].GetDouble();
        Output.WriteLine($"{kind}{(twoSided ? " dos dois lados" : "")}, chapa de {thickness * 1000} mm: M_j,Rd {norm:F0} kN·m, colapso {last:F0} kN·m, razão {last / norm:F2}");
        // Parafuso preso num nó só e soldas fora do modelo: o colapso sai baixo, e a norma pode empatar com ele. Dos dois lados
        // governa o painel da alma, que na norma não conta as mesas e os enrijecedores em pórtico nem desconta a cortante do pilar.
        Assert.InRange(last / norm, 0.97, twoSided ? 1.7 : 1.4);
    }

    /// <summary>Pilar CS 300 × 62 e duas vigas VS 450 × 51 até a cumeeira, em x = 10 m, <paramref name="rise"/> acima do beiral; dos dois lados, mais o pilar de cima e a viga espelhada.</summary>
    private static StructuralModel Portal(double rise, bool twoSided)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var (knee, ridge) = (model.AddNode(1, 0, 0, 6), model.AddNode(2, 10, 0, 6 + rise));
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), knee, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, knee, ridge, Profile("VS 450 x 51"), steel));
        model.AddMember(new Member(3, ridge, model.AddNode(4, 20, 0, 6), Profile("VS 450 x 51"), steel));
        if (twoSided)
        {
            model.AddMember(new Member(5, knee, model.AddNode(5, 0, 0, 10), Profile("CS 300 x 62"), steel));
            model.AddMember(new Member(6, knee, model.AddNode(6, -10, 0, 6 + rise), Profile("VS 450 x 51"), steel));
        }

        return model;
    }

    private sealed class Moment(double m) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => new[] { new SectionForces(0, 0, 0, 0, 0, At(memberId), 0), new SectionForces(6, 0, 0, 0, 0, At(memberId), 0) };

        // Vento: a viga 6, do outro lado do pilar, tem o momento de sinal trocado.
        private double At(int memberId) => memberId == 6 ? -m : m;
    }
}
