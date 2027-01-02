using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Dimensionamento automático das ligações articuladas geradas (ADR 0164): parte dos valores iniciais
/// (<see cref="ConnectionDefaults"/>) e sobe, nesta ordem, a espessura da chapa (ou da cantoneira) e o diâmetro dos
/// parafusos, até a verificação de <see cref="ConnectionChecks"/> passar na cortante dada. Para no primeiro degrau que
/// passa; se nenhum passar, fica o de menor aproveitamento. A furação (linhas, passo e distâncias) é a dos valores
/// iniciais.
/// </summary>
public static class ConnectionSizing
{
    private static readonly double[] Diameters = { 0.016, 0.020, 0.022, 0.024, 0.027 };
    private static readonly double[] Thicknesses = { 0.0095, 0.0125, 0.016, 0.019 };

    // Chapa de cisalhamento mais fina que a inicial, por último: a que não punciona a alma fina do apoio (SCI P358, Check 10).
    private static readonly double[] Thinner = { 0.008, 0.0063 };

    /// <summary>Os valores iniciais do tipo.</summary>
    public static SteelConnection Start(StructuralModel model, ConnectionKind kind, int id, int node, int supportingMember, int supportedMember, SupportFace face) =>
        kind switch
        {
            ConnectionKind.DoubleAngle => ConnectionDefaults.DoubleAngle(model, id, node, supportingMember, supportedMember, face),
            ConnectionKind.EndPlate => ConnectionDefaults.EndPlate(model, id, node, supportingMember, supportedMember, face),
            _ => ConnectionDefaults.ShearPlate(model, id, node, supportingMember, supportedMember, face),
        };

    /// <summary>A primeira ligação da escada que passa na cortante e na normal (kN; a normal só a chapa de cisalhamento lê), na ordem dos tipos dados.</summary>
    public static SteelConnection Size(StructuralModel model, IReadOnlyList<SteelConnection> kinds, double shear, double axial = 0)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(kinds);
        SteelConnection? best = null;
        var lowest = double.MaxValue;
        foreach (var c in kinds.SelectMany(k => Ladder(k, BeamSkew.Of(model, k)?.Throat ?? 1)))
        {
            var (trail, _) = ConnectionChecks.Check(model, c, shear, axial);
            if (trail?.Verdict is not { } verdict)
            {
                continue;
            }

            if (verdict.Ok)
            {
                return c;
            }

            if (verdict.Utilization < lowest)
            {
                (best, lowest) = (c, verdict.Utilization);
            }
        }

        // Nenhum degrau passa (pressão de contato na alma fina da viga): mais uma linha de parafusos, enquanto a chapa ou a
        // cantoneira couber na alma (até 0,8 da altura livre entre as mesas).
        if (best is not null && kinds.Count > 0 && Taller(model, best) is { } taller)
        {
            return Size(model, [taller], shear, axial) is var t && ConnectionChecks.Check(model, t, shear, axial).Trail?.Verdict is { } v && v.Utilization < lowest ? t : best;
        }

        return best ?? kinds[0];
    }

    /// <summary>A ligação com mais uma linha de parafusos e a peça mais comprida, se ainda couber na alma da viga; nulo senão.</summary>
    private static SteelConnection? Taller(StructuralModel model, SteelConnection c)
    {
        var beam = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        if (beam is null || ConnectionChecks.Dimension(beam, "d") is not { } d || ConnectionChecks.Dimension(beam, "tf") is not { } tf)
        {
            return null;
        }

        // Não cabendo com o passo de partida (70 mm), a 60 mm: 3·d_b até o parafuso de 20 mm e 2,7·d_b até o de 22 mm.
        BoltGroup? More(BoltGroup g) => new[] { g.Pitch, 0.060 }.Where(p => p <= g.Pitch && g.Rows * p + 2 * g.EdgeDistance <= 0.8 * (d - 2 * tf) + 1e-9)
            .Select(p => g with { Rows = g.Rows + 1, Pitch = p }).FirstOrDefault();
        static double Height(BoltGroup g) => (g.Rows - 1) * g.Pitch + 2 * g.EdgeDistance;
        return c switch
        {
            ShearPlateConnection p when More(p.Bolts) is { } g => new ShearPlateConnection(p.Id, p.Node, p.SupportingMember, p.SupportedMember, p.Face,
                p.Plate with { Height = Height(g) }, g, p.Weld with { Length = Height(g) }),
            DoubleAngleConnection a when More(a.BeamBolts) is { } g => new DoubleAngleConnection(a.Id, a.Node, a.SupportingMember, a.SupportedMember, a.Face,
                a.Angles with { Length = Height(g) }, g, a.SupportBolts with { Rows = g.Rows, Pitch = g.Pitch }),
            _ => null,
        };
    }

    /// <summary>
    /// Os degraus de um tipo, do mais leve ao mais pesado: para cada diâmetro, as espessuras. O filete acompanha a chapa:
    /// 6 mm até 12,5 mm e 8 mm acima (escolha prática; a perna mínima da NBR 8800 fica abaixo disso).
    /// </summary>
    /// <param name="throat">Garganta do filete da viga esconsa sobre a do esquadro (<see cref="BeamSkew.Throat"/>).</param>
    public static IEnumerable<SteelConnection> Ladder(SteelConnection c, double throat = 1)
    {
        ArgumentNullException.ThrowIfNull(c);
        var first = c switch
        {
            ShearPlateConnection p => p.Plate.Thickness,
            EndPlateConnection p => p.Plate.Thickness,
            DoubleAngleConnection a => a.Angles.Thickness,
            _ => 0,
        };
        var thin = c is ShearPlateConnection ? Thinner.Where(t => t < first - 1e-9) : [];
        foreach (var (d, t) in Diameters.SelectMany(d => Thicknesses.Where(x => x > first + 1e-9).Prepend(first).Select(t => (d, t)))
            .Concat(Diameters.SelectMany(d => thin.Select(t => (d, t)))))
        {
            var leg = t > 0.0125 + 1e-9 ? 0.008 : 0.006;
            switch (c)
            {
                case ShearPlateConnection p:
                    yield return new ShearPlateConnection(p.Id, p.Node, p.SupportingMember, p.SupportedMember, p.Face,
                        p.Plate with { Thickness = t }, p.Bolts with { Diameter = d }, p.Weld with { Leg = Math.Max(leg, ShearPlateDesign.MinLeg(p.Plate with { Thickness = t }, throat)) });
                    break;
                case EndPlateConnection p:
                    yield return new EndPlateConnection(p.Id, p.Node, p.SupportingMember, p.SupportedMember, p.Face,
                        p.Plate with { Thickness = t }, p.Bolts with { Diameter = d }, p.FlangeWeld with { Leg = leg }, p.WebWeld with { Leg = leg });
                    break;
                case DoubleAngleConnection a:
                    yield return new DoubleAngleConnection(a.Id, a.Node, a.SupportingMember, a.SupportedMember, a.Face,
                        a.Angles with { Thickness = t }, a.BeamBolts with { Diameter = d }, a.SupportBolts with { Diameter = d });
                    break;
            }
        }
    }

    /// <summary>
    /// Articulada soldada: a chapa de cisalhamento dimensionada, soldada no apoio (como já vem) e na alma da viga no lugar
    /// dos parafusos, com filete da mesma perna dos dois lados da chapa ao longo da altura dela.
    /// </summary>
    public static GenericConnection Welded(StructuralModel model, ShearPlateConnection p)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(p);
        var g = ConnectionTemplates.ToGeneric(model, p);
        var plate = g.Operations.OfType<PlateOperation>().First().Id;
        var ops = g.Operations.Select(o => o is BoltOperation b
            ? new WeldOperation(b.Id, plate, p.SupportedMember, true, p.Weld with { Length = 2 * p.Plate.Height })
            : o).ToList();
        return new GenericConnection(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, ops) { Template = "WeldedShearPlate" };
    }

    /// <summary>
    /// Dimensiona uma ligação genérica pelos elementos finitos (ADR 0164, como no fluxo de referência, ADR 0163): sobe o
    /// diâmetro dos parafusos (20, 22, 24 e 27 mm, os métricos da NBR 8800, Tabela 14) e, em cada um, a espessura da chapa (16, 19, 25 e 31,5 mm) até a verificação
    /// por peça (<see cref="ConnectionFem.Check"/>, análise linear) passar em todas as peças da ligação (as barras ficam
    /// com o dimensionamento delas); se nenhum passar, fica o de menor
    /// aproveitamento.
    /// </summary>
    /// <param name="make">Monta a ligação para a espessura (m) e o diâmetro (m).</param>
    public static GenericConnection SizeByFem(StructuralModel model, Func<double, double, GenericConnection> make, IReadOnlyList<MemberLoad> loads, double meshSize = 0.05)
    {
        ArgumentNullException.ThrowIfNull(make);
        return SizeByFem(model, PlateRungs.Select(r => make(r.Thickness, r.Diameter)), loads, meshSize);
    }

    /// <summary>Degraus da chapa com mísula ou estendida: diâmetro (m) por fora e espessura (m) por dentro.</summary>
    internal static readonly (double Thickness, double Diameter)[] PlateRungs =
        [.. new[] { 0.020, 0.022, 0.024, 0.027 }.SelectMany(d => new[] { 0.016, 0.019, 0.025, 0.0315 }.Select(t => (t, d)))];

    /// <summary>
    /// O primeiro degrau de <paramref name="ladder"/> (do mais leve ao mais pesado) que passa na verificação por peça
    /// pelos elementos finitos (<see cref="ConnectionFem.Check"/>, análise linear, só as peças da ligação: chapas,
    /// parafusos e soldas); se nenhum passar, o de menor aproveitamento.
    /// </summary>
    public static GenericConnection SizeByFem(StructuralModel model, IEnumerable<GenericConnection> ladder, IReadOnlyList<MemberLoad> loads, double meshSize = 0.05)
    {
        ArgumentNullException.ThrowIfNull(ladder);
        var rungs = ladder.ToList();
        return rungs[Rung(model, rungs, loads, meshSize)];
    }

    /// <summary>O degrau de <see cref="SizeByFem(StructuralModel, IEnumerable{GenericConnection}, IReadOnlyList{MemberLoad}, double)"/>, pelo número.</summary>
    /// <param name="width">Degraus analisados ao mesmo tempo (em paralelo) depois do primeiro; o resultado é o mesmo da subida um a um.</param>
    /// <param name="norm">Aproveitamento pela norma (método dos componentes, montagem); o degrau acima de 1 cai sem rodar os elementos finitos.</param>
    /// <param name="also">Outras combinações que governam (<see cref="GoverningLoadSets"/>): o degrau passa em todas, como na verificação.</param>
    internal static int Rung(StructuralModel model, IReadOnlyList<GenericConnection> ladder, IReadOnlyList<MemberLoad> loads, double meshSize, int width = 1,
        Func<GenericConnection, double>? norm = null, IReadOnlyList<IReadOnlyList<MemberLoad>>? also = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(ladder);
        ArgumentNullException.ThrowIfNull(loads);
        var best = -1;
        var lowest = double.MaxValue;
        // O primeiro degrau sozinho (o mais comum é passar nele); depois, de 'width' em 'width'.
        for (int start = 0, step = 1; start < ladder.Count; start += step, step = width)
        {
            // As barras são do dimensionamento delas.
            var batch = Enumerable.Range(start, Math.Min(step, ladder.Count - start)).AsParallel().AsOrdered()
                .Select(i => (Norm: norm?.Invoke(ladder[i]) ?? 0, Index: i))
                .Select(x => (x.Norm, Fem: x.Norm > 1 ? null
                    : ConnectionFem.AnalyzeEach(model, ladder[x.Index], [loads, .. also ?? []], meshSize).SelectMany(fem => ConnectionFem.Check(model, ladder[x.Index], fem)).Where(p => p.Part > 0).ToList()))
                .ToList();
            for (var k = 0; k < batch.Count; k++)
            {
                if (batch[k].Fem is { } fem && fem.All(x => x.Ok))
                {
                    return start + k;
                }

                var worst = Math.Max(batch[k].Norm, batch[k].Fem?.Select(x => x.Utilization).DefaultIfEmpty(0).Max() ?? 0);
                if (worst < lowest || best < 0)
                {
                    (best, lowest) = (start + k, worst);
                }
            }
        }

        // Nenhum degrau passa na norma (painel ou alma do pilar, que a chapa não resolve): a escada só pelos elementos finitos.
        if (norm is not null && ladder.Count > 0 && ladder.All(g => norm(g) > 1))
        {
            return Rung(model, ladder, loads, meshSize, width, also: also);
        }

        return best >= 0 ? best : throw new ArgumentException("Escada de dimensionamento vazia.", nameof(ladder));
    }

    /// <summary>
    /// Aproveitamento da ligação pelo método dos componentes em todas as combinações últimas, com os limites de montagem
    /// (<see cref="EndPlateMomentDesign.Governing"/>); zero no modelo pronto que não se mede por ele.
    /// </summary>
    public static double NormUtilization(StructuralModel model, Codes.Design.IDesignForces forces, GenericConnection g) =>
        WebContinuityDesign.Need(model, forces, g) is { } need ? (need.Reserved + need.Own) / need.Thickness
        : EndPlateMomentDesign.Governing(model, forces, g) is { } step
            ? step.All().Select(s => s.Verdict).OfType<Codes.Trail.TrailVerdict>().Select(v => v.Ok ? Math.Min(v.Utilization, 1) : Math.Max(v.Utilization, 1 + 1e-9)).DefaultIfEmpty(0).Max()
            : 0;

    /// <summary>
    /// As cargas da combinação última de maior momento na ponta das barras apoiadas (<see cref="ConnectionForces.At"/>,
    /// <see cref="ConnectionFem.LoadsFrom"/>), com a força mínima (<see cref="MinimumForce.Raise"/>); nulo sem combinação.
    /// </summary>
    /// <param name="byShear">Pela maior cortante (articuladas), no lugar do maior momento.</param>
    public static IReadOnlyList<MemberLoad>? GoverningLoads(StructuralModel model, Codes.Design.IDesignForces forces, SteelConnection c, bool byShear = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(c);
        var ends = ConnectionForces.At(model, forces, c, ForceFilter.All);
        var governing = ends.Where(e => e.Member != c.SupportingMember)
            .MaxBy(e => byShear ? Math.Sqrt(e.Forces.Vy * e.Forces.Vy + e.Forces.Vz * e.Forces.Vz)
                : Math.Sqrt(e.Forces.My * e.Forces.My + e.Forces.Mz * e.Forces.Mz) + 1e-6 * Math.Abs(e.Forces.Vz));
        return governing is null ? null : MinimumForce.Raise(model, forces, c, ConnectionFem.LoadsFrom(model, c, ends.Where(e => e.Combination == governing.Combination)));
    }

    /// <summary>
    /// As cargas das combinações últimas de maior momento, maior cortante e maior normal na ponta de cada barra apoiada, sem
    /// repetir combinação; vazio sem combinação.
    /// </summary>
    public static IReadOnlyList<(string Combination, IReadOnlyList<MemberLoad> Loads)> GoverningLoadSets(StructuralModel model, Codes.Design.IDesignForces forces, SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(c);
        var ends = ConnectionForces.At(model, forces, c, ForceFilter.All);
        // Com vigas dos dois lados (formato 31), a do outro lado também governa.
        var mine = ends.Where(e => e.Member != c.SupportingMember).ToList();
        if (mine.Count == 0)
        {
            return [];
        }

        // Cada viga com as piores combinações dela: a de um lado pode governar numa, e a do outro, em outra.
        var picks = mine.GroupBy(e => e.Member).SelectMany(own => new[]
        {
            own.MaxBy(e => Math.Sqrt(e.Forces.My * e.Forces.My + e.Forces.Mz * e.Forces.Mz) + 1e-6 * Math.Abs(e.Forces.Vz))!,
            own.MaxBy(e => Math.Sqrt(e.Forces.Vy * e.Forces.Vy + e.Forces.Vz * e.Forces.Vz))!,
            own.MaxBy(e => Math.Abs(e.Forces.N))!,
        });
        return [.. picks.Select(p => p.Combination).Distinct()
            .Select(name => (name, MinimumForce.Raise(model, forces, c, ConnectionFem.LoadsFrom(model, c, ends.Where(e => e.Combination == name)))))];
    }

    /// <summary>Chave de agrupamento: tipo, espessura e diâmetro (ligações iguais depois do dimensionamento).</summary>
    internal static string Key(SteelConnection c) => c switch
    {
        ShearPlateConnection p => $"{nameof(ShearPlateConnection)}|{p.Plate.Thickness}|{p.Bolts.Diameter}",
        EndPlateConnection p => $"{nameof(EndPlateConnection)}|{p.Plate.Thickness}|{p.Bolts.Diameter}",
        DoubleAngleConnection a => $"{nameof(DoubleAngleConnection)}|{a.Angles.Thickness}|{a.BeamBolts.Diameter}",
        GenericConnection g => $"{nameof(GenericConnection)}|{string.Join(";", g.Operations.OfType<PlateOperation>().Select(o => o.Thickness))}",
        _ => c.GetType().Name,
    };
}
