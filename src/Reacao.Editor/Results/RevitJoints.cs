using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Interop.Revit;

namespace Reacao.Editor.Results;

/// <summary>Ligações do modelo no pacote do Revit, como ligação padrão dele (ADR 0180, 10.1d; tabela de <see cref="RevitConnections"/>).</summary>
public static class RevitJoints
{
    /// <summary>O pacote com as ligações que têm tipo no Revit; as outras ficam de fora, com o motivo no aviso.</summary>
    public static RevitPackage AddTo(RevitPackage package, StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(model);
        var (connections, warnings) = (new List<RevitConnection>(), new List<string>());
        foreach (var spec in model.Connections.Select(c => RevitConnections.Map(model, c)))
        {
            // Dois trechos da mesma peça são um elemento só no Revit.
            var bars = spec.Members.Select(m => RevitExchange.ElementOf(package, model, m)).Distinct().ToList();
            if (spec.RevitType is null || bars.Count == 0)
            {
                warnings.Add($"Ligação {spec.Connection} não vai para o Revit: {spec.Missing ?? "sem barras"}.");
                continue;
            }

            if (bars.Count != RevitConnections.BarsOf(spec.RevitType) && !(spec.RevitType == "Side rail connection bolts" && bars.Count > 2))
            {
                warnings.Add($"Ligação {spec.Connection} não vai para o Revit: {spec.RevitType} liga {RevitConnections.BarsOf(spec.RevitType)} elemento(s) dele, e aqui são {bars.Count}.");
                continue;
            }

            var node = model.GetNode(spec.Node);
            connections.Add(new RevitConnection(spec.Connection, spec.RevitType, bars, new RevitPoint(node.X, node.Y, node.Z), spec.Values, spec.Texts)
            {
                TypeId = RevitConnections.Guids[spec.RevitType],
            });
        }

        return package with { Connections = connections, Warnings = [.. package.Warnings, .. warnings] };
    }

    /// <summary>
    /// Ligações do Revit que o modelo ainda não tem, como modelo pronto do Reação do mesmo tipo: as medidas são as iniciais pelos
    /// perfis, porque as do Revit não vêm no pacote. A que já existe no nó fica como está.
    /// </summary>
    public static (IReadOnlyList<SteelConnection> New, IReadOnlyList<string> Warnings) Read(RevitPackage package, StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(model);
        var (added, warnings) = (new List<SteelConnection>(), new List<string>());
        var next = model.Connections.Select(c => c.Id).Concat(package.Connections.Select(c => c.Number)).DefaultIfEmpty(0).Max() + 1;
        foreach (var c in package.Connections)
        {
            var type = RevitConnections.Guids.FirstOrDefault(g => g.Value == c.TypeId).Key ?? c.Type;
            if (c.Number > 0 && model.Connections.FirstOrDefault(x => x.Id == c.Number) is { } here)
            {
                if (RevitConnections.Map(model, here).RevitType != type)
                    warnings.Add($"Ligação {c.Number}: no Revit ela é \"{type}\"; mantida a do Reação.");
                continue;
            }

            // Um elemento do Revit pode ser uma peça de vários trechos: vale o que chega ao nó, o de cima ou da frente se são dois.
            var pieces = c.Bars.Select(b => model.Members.Where(m => RevitExchange.ElementOf(package, model, m.Id) == b).ToList()).ToList();
            var node = pieces.SelectMany(p => p).SelectMany(m => new[] { m.Start, m.End }).Distinct()
                .Where(n => pieces.All(p => p.Exists(m => m.Start.Id == n.Id || m.End.Id == n.Id))).MinBy(n => c.Point.DistanceTo(new RevitPoint(n.X, n.Y, n.Z)));
            if (node is null)
            {
                warnings.Add($"Ligação \"{type}\" do Revit nas barras {string.Join(", ", c.Bars)}: elas não se encontram num nó do modelo; não entrou.");
                continue;
            }

            var members = pieces.ConvertAll(p => p.Where(m => m.Start.Id == node.Id || m.End.Id == node.Id).MaxBy(m => m.Id)!);
            if (model.Connections.Concat(added).Any(x => x.Node == node.Id
                && (x.SupportedMember == members[^1].Id || (x as GenericConnection)?.OtherMembers?.Contains(members[^1].Id) == true)))
                continue;
            var id = c.Number > 0 ? c.Number : next++;
            if (Candidates(model, id, node.Id, members).FirstOrDefault(x => RevitConnections.Map(model, x).RevitType == type) is { } made)
                added.Add(made);
            else
                warnings.Add($"Ligação \"{type}\" do Revit nas barras {string.Join(", ", c.Bars)}: o Reação não tem modelo pronto dela para essas barras; não entrou.");
        }

        if (added.Count > 0)
            warnings.Add($"{added.Count} ligação(ões) do Revit entraram com as medidas iniciais do Reação: confira chapas e parafusos em Ligações.");
        return (added, warnings);
    }

    /// <summary>Modelos prontos para as barras no nó. O apoio é a primeira no catálogo do Revit; se não servir, uma das outras.</summary>
    private static IEnumerable<SteelConnection> Candidates(StructuralModel model, int id, int node, List<Member> members)
    {
        if (members.Count == 1)
            return [ConnectionDefaults.ColumnBase(model, id, node, members[0].Id)];
        var orders = members.Select(s => (Support: s, Others: members.Where(m => m != s).ToList())).ToList();
        var two = members.Count != 2 ? [] : orders.SelectMany(p =>
        {
            var (support, beam) = (p.Support.Id, p.Others[0].Id);
            var face = ConnectionGenerator.FaceAt(p.Support, p.Others[0], node);
            return ConnectionLibrary.Options(model, id, node, support, beam, face).Where(o => o.Fits).Select(o => o.Connection).OfType<SteelConnection>()
                .Concat(ClassicTemplates.Options(model, id, node, support, beam, face).Select(o => o.Connection))
                .Append(ConnectionDefaults.Splice(model, id, node, support, beam));
        });
        return two.Concat(orders.SelectMany(p => Shared(model, id, node, p.Support.Id, p.Others)).Concat(Crossings(model, id, node, members)).Select(Try).OfType<SteelConnection>());
    }

    /// <summary>Modelos em que a primeira barra apoia as outras: duas vigas numa alma, diagonais numa cartela, terças na mesa.</summary>
    private static IEnumerable<Func<SteelConnection>> Shared(StructuralModel model, int id, int node, int support, List<Member> others)
    {
        var ids = others.ConvertAll(m => m.Id);
        if (ids.Count == 2)
        {
            yield return () => ClassicTemplates.DoubleSidedEndPlate(model, id, node, support, ids[0], ids[1]);
            yield return () => ClassicTemplates.DoubleSidedClipAngles(model, id, node, support, ids[0], ids[1]);
            yield return () => ClassicTemplates.ThroughPlate(model, id, node, support, ids[0], ids[1]);
            yield return () => ClassicTemplates.MomentBeamToBeam(model, id, node, support, ids[0], ids[1]);
        }

        foreach (var braces in Layouts(others))
            yield return () => ids.Count == 1 ? BracingTemplates.Brace(model, id, node, ids[0], support, braces[0].Layout) : BracingTemplates.Gusset(model, id, node, support, braces);
        foreach (var braces in Layouts(others).Where(b => b.Count == 1 && !b[0].Layout.Welded && !b[0].Layout.Sandwich))
            yield return () => BracingTemplates.AngleCleat(model, id, node, ids[0], support, braces[0].Layout, BracingDesign.CleatDefault(braces[0].Layout));
        foreach (var braces in Layouts(others).Where(b => b.Count == 1 && !b[0].Layout.Welded))
            if (BracingDesign.Section(others[0]) is { Shape: BraceShape.ISection } ib && BracingDesign.FlangeAngleDefault(ib, braces[0].Layout) is { } fa)
                yield return () => BracingTemplates.IAngleSplice(model, id, node, ids[0], support, braces[0].Layout, fa);
        if (ids.Count == 1 && BracingDesign.Section(others[0]) is { Shape: BraceShape.ISection })
            yield return () => BracingTemplates.IStub(model, id, node, ids[0], support, BracingTemplates.IStubDefault(model, ids[0]));
        if (ids.Count == 1 && BracingDesign.Section(others[0]) is { Shape: BraceShape.Flat } flat)
            yield return () => BracingTemplates.TensionBolt(model, id, node, ids[0], support, TensionBoltDesign.Default(flat.Width));
        if (ids.Count > 2 || PurlinDesign.Section(others[0]) is not { } purlin)
            yield break;
        foreach (var layout in new[] { PurlinDesign.Ladder(purlin), PurlinDesign.Ladder(purlin, true), PurlinDesign.Ladder(purlin, false, PurlinSeat.Angle), PurlinDesign.Ladder(purlin, false, PurlinSeat.Folded), PurlinDesign.Ladder(purlin, false, PurlinSeat.Tee) })
            yield return () => PurlinTemplates.Cleat(model, id, node, support, ids, layout.First());
        if (ids.Count == 2)
            yield return () => PurlinTemplates.Lap(model, id, node, support, ids[0], ids[1], PurlinDesign.Ladder(purlin).First(), PurlinDesign.Laps[0], 2);
    }

    /// <summary>Três ou mais diagonais numa chapa no meio, sem barra de apoio.</summary>
    private static IEnumerable<Func<SteelConnection>> Crossings(StructuralModel model, int id, int node, List<Member> members) =>
        members.Count < 3 ? [] : Layouts(members).Select(b => (Func<SteelConnection>)(() => BracingTemplates.Crossing(model, id, node, b)));

    /// <summary>As medidas iniciais das diagonais: parafusadas, soldadas e entre duas chapas. Vazio se alguma não é perfil de diagonal.</summary>
    private static IEnumerable<IReadOnlyList<(int Brace, BraceLayout Layout)>> Layouts(List<Member> braces)
    {
        var sections = braces.ConvertAll(BracingDesign.Section);
        if (sections.Contains(null))
            yield break;
        foreach (var pick in new Func<BraceSection, BraceLayout?>[]
            { s => BracingDesign.Ladder(s, false).First(), s => BracingDesign.Ladder(s, true).First(), s => BracingDesign.Ladder(s, false).FirstOrDefault(l => l.Sandwich) })
        {
            var layouts = sections.ConvertAll(s => pick(s!));
            if (!layouts.Contains(null))
                yield return braces.Zip(layouts, (m, l) => (m.Id, l!)).ToList();
        }
    }

    /// <summary>Os modelos prontos recusam barras que não servem (perfil, ângulo, plano) com exceção: aqui é só passar ao próximo.</summary>
    private static SteelConnection? Try(Func<SteelConnection> make)
    {
        try
        {
            return make();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
