using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Steel;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Grava as medidas do Reação nas ligações padrão do Revit. A API do Revit não abre os parâmetros delas; quem abre é a do
/// Advance Steel que vem com o Revit (pasta AddIns\SteelConnections). Ela não está no NuGet, por isso a chamada é por nome.
/// O Revit monta as peças sozinho, com o programa parado, depois da transação que cria a ligação: só então há o que mudar.
/// </summary>
internal static class ConnectionSizer
{
    /// <summary>Tempo dado ao Revit para montar as peças. Só conta enquanto nenhuma nova aparece.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static (Document Doc, List<string> Lines)? _last;

    /// <summary>O que aconteceu com as medidas da última entrega neste projeto.</summary>
    public static IReadOnlyList<string> Report(Document doc) => _last is { } last && last.Doc.IsValidObject && last.Doc.Equals(doc) ? last.Lines : [];

    /// <summary>Espera as peças das ligações e grava as medidas nelas; depois, corta na face do pilar as diagonais recém-criadas.</summary>
    public static void Watch(Document doc, IReadOnlyList<RevitConnection> connections, IReadOnlyList<RevitConnection> gussets, IReadOnlyList<RevitPlate> plates, IReadOnlyList<RevitBar> skewed)
    {
        var pending = connections.Where(c => RevitConnectionSizes.Of(c).Count > 0).ToDictionary(c => c.Number);
        if (connections.Count == 0 && gussets.Count == 0 && plates.Count == 0 && skewed.Count == 0)
            return;

        var report = new List<string>();
        _last = (doc, report);
        if (connections.Where(c => !pending.ContainsKey(c.Number)).Select(c => $"{c.Number} ({c.Type})").ToList() is { Count: > 0 } without)
            report.Add($"Ligações com as medidas padrão do Revit, a acertar pelo memorial: {string.Join(", ", without)}.");
        if (pending.Count == 0 && gussets.Count == 0 && plates.Count == 0 && skewed.Count == 0)
            return;

        report.Add($"Medidas do Reação ainda por gravar em {pending.Count} ligação(ões): espere o Revit montar as peças.");
        var waiting = report.Count - 1;
        var (sized, last) = (0, DateTime.UtcNow);
        var app = new UIApplication(doc.Application);
        app.Idling += Tick;

        void Tick(object? sender, IdlingEventArgs e)
        {
            if (!doc.IsValidObject)
            {
                app.Idling -= Tick;
                return;
            }

            try
            {
                using var collector = new FilteredElementCollector(doc);
                var ready = collector.OfClass(typeof(StructuralConnectionHandler)).Cast<StructuralConnectionHandler>()
                    .Where(h => BarNumbers.Of(h) is { } n && pending.ContainsKey(n) && h.GetSubelements().Count > 0).ToList();
                foreach (var handler in ready)
                {
                    pending.Remove(BarNumbers.Of(handler)!.Value, out var c);
                    if (Write(doc, handler, c!) is { } problem)
                        report.Add($"Ligação {c!.Number} ({c.Type}): {problem}");
                    else
                        sized++;
                }

                if (ready.Count > 0)
                    last = DateTime.UtcNow;
                if (pending.Count > 0 && DateTime.UtcNow - last < Patience)
                    return;
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException x)
            {
                report.Add($"As medidas do Reação pararam no meio: {x.Message}");
            }

            app.Idling -= Tick;
            report[waiting] = $"{sized} ligação(ões) com as medidas do Reação.";
            if (skewed.Count > 0)
                report.Add(Cut(doc, skewed));
            if (gussets.Count > 0)
                report.AddRange(GussetPieces.Create(doc, gussets));
            if (plates.Count > 0)
                report.AddRange(GussetPieces.Create(doc, plates));
            Steel(doc, connections, report);
            report.AddRange(connections.Concat(gussets).Select(RevitConnectionSizes.Difference).OfType<string>().Distinct());
        }
    }

    /// <summary>
    /// Em cada peça das ligações: a marca com o nome da ligação, para as listas do Revit dizerem onde ela vai, e nas chapas o aço, que é o material do
    /// projeto com esse nome. A ligação inteira não tem esses parâmetros.
    /// </summary>
    private static void Steel(Document doc, IReadOnlyList<RevitConnection> connections, List<string> report)
    {
        var known = connections.ToDictionary(c => c.Number);
        var found = connections.Select(c => c.Texts.GetValueOrDefault("plate.steel")).OfType<string>().Distinct()
            .ToDictionary(s => s, s => MaterialOf(doc, s));
        if (found.Where(f => f.Value is null).Select(f => f.Key).ToList() is { Count: > 0 } missing)
            report.Add($"O projeto não tem o material {string.Join(", ", missing)}: as chapas ficaram com o do Revit.");
        using var collector = new FilteredElementCollector(doc);
        var (material, mark) = (new ElementId(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM), new ElementId(BuiltInParameter.ALL_MODEL_MARK));
        using var transaction = new Transaction(doc, "Aço e marca das peças das ligações");
        transaction.Start();
        foreach (var handler in collector.OfClass(typeof(StructuralConnectionHandler)).Cast<StructuralConnectionHandler>().ToList())
        {
            if (BarNumbers.Of(handler) is not { } n || !known.TryGetValue(n, out var c))
                continue;
            foreach (var part in handler.GetSubelements())
            {
                if (part.HasParameter(mark) && part.IsParameterModifiable(mark) && part.GetParameterValue(mark) is not StringParameterValue { Value.Length: > 0 })
                {
                    // O diâmetro do chumbador sai vazio na lista do Revit.
                    using var name = new StringParameterValue(part.Category?.BuiltInCategory == BuiltInCategory.OST_StructConnectionAnchors && c.Values.TryGetValue("anchor.diameter", out var d)
                        ? $"Ø{d * 1000:0.#} {c.Texts.GetValueOrDefault("anchor.grade")}".TrimEnd()
                        : part.Category?.BuiltInCategory == BuiltInCategory.OST_StructConnectionBolts ? RevitConnectionSizes.BoltName(c) : RevitConnectionSizes.NameOf(c.Type));
                    part.SetParameterValue(mark, name);
                }

                if (part.Category?.BuiltInCategory != BuiltInCategory.OST_StructConnectionPlates || c.Texts.GetValueOrDefault("plate.steel") is not { } steel || found[steel] is not { } id
                    || !part.HasParameter(material) || !part.IsParameterModifiable(material))
                    continue;
                using var value = new ElementIdParameterValue(id);
                part.SetParameterValue(material, value);
            }
        }

        transaction.Commit();
    }

    /// <summary>O material do projeto com o nome deste aço; nulo quando não há.</summary>
    internal static ElementId? MaterialOf(Document doc, string steel)
    {
        using var materials = new FilteredElementCollector(doc);
        return materials.OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(m => RevitNames.MaterialKey(m.Name).Contains(RevitNames.MaterialKey(steel)))?.Id;
    }

    /// <summary>Grava as medidas numa ligação com peças; devolve o problema, ou nulo.</summary>
    private static string? Write(Document doc, StructuralConnectionHandler handler, RevitConnection c)
    {
        try
        {
            using var transaction = Begin(doc, "Medidas do Reação");
            dynamic? joint = Open(doc, handler);
            if (joint is null)
                return "o Revit não abriu os parâmetros dela; ficou com as medidas padrão.";

            // O diâmetro novo do parafuso desfaz medidas gravadas junto com ele: o que não ficou é gravado de novo.
            var left = RevitConnectionSizes.Of(c);
            for (var pass = 0; pass < 3 && left.Count > 0; pass++)
            {
                var filer = joint.Save();
                foreach (var (name, value) in left)
                    filer.WriteItem((dynamic)value, name);
                joint.Load(filer);
                joint.UpdateDrivenConstruction();
                var now = (System.Collections.IDictionary)joint.Save().GetItems();
                left = [.. RevitConnectionSizes.Of(c).Where(p => now[p.Name] is not { } kept || (p.Value is double d ? kept is not double k || Math.Abs(k - d) > 0.05 : !p.Value.Equals(kept)))];
            }

            var shape = Fit(joint, c);
            // Diâmetro fora do catálogo passa sem erro e deixa um chumbador de poucos centímetros.
            var stub = false;
            var parts = 0;
            foreach (object part in joint.CreatedObjects)
            {
                parts++;
                stub |= part.GetType().Name.Contains("Anchor") && part.GetType().GetProperty("ScrewLength")?.GetValue(part) is < 100.0;
            }

            if (parts == 0)
                return "o Revit apagou as peças com as medidas do Reação; ficou com as medidas padrão.";
            ((dynamic)transaction).Commit();
            return stub ? "o catálogo do Revit não tem esse chumbador: acerte o diâmetro e o comprimento."
                : left.Count > 0 ? $"o Revit não aceitou {string.Join(", ", left.Select(p => p.Name))}: confira as medidas." : shape;
        }
        catch (Exception e) when (IsSteelFailure(e))
        {
            return $"medidas não gravadas, ficou com as padrão do Revit: {(e as TargetInvocationException)?.InnerException?.Message ?? e.Message}";
        }
    }

    /// <summary>Acerta a cartela pela chapa que o Revit montou: o lado das projeções e o comprimento só se conhecem depois. Devolve o problema, ou nulo.</summary>
    private static string? Fit(dynamic joint, RevitConnection c)
    {
        if (!c.Values.TryGetValue("plate.side", out var side) || !c.Values.TryGetValue("plate.width", out var length) || !c.Values.TryGetValue("plate.height", out var width))
            return null;
        (side, length, width) = (side * 1000, length * 1000, width * 1000);
        (double Width, double Length) Plate()
        {
            foreach (object part in joint.CreatedObjects)
            {
                if (part.GetType().Name == "Plate")
                    return ((dynamic)part).Width is double w && ((dynamic)part).Length is double l ? (w, l) : default;
            }

            return default;
        }

        void Set(params (string Name, double Value)[] values)
        {
            var filer = joint.Save();
            foreach (var (name, value) in values)
                filer.WriteItem(value, name);
            joint.Load(filer);
            joint.UpdateDrivenConstruction();
        }

        // Centro dos parafusos ao longo da diagonal, a partir do nó.
        double? Bolts()
        {
            foreach (object part in joint.CreatedObjects)
            {
                if (part.GetType().Name.EndsWith("ScrewBoltPattern", StringComparison.Ordinal))
                {
                    var at = ((dynamic)part).Center;
                    return ((double)at.x - c.Point.X * 1000) * c.Values["brace.x"] + ((double)at.y - c.Point.Y * 1000) * c.Values["brace.y"] + ((double)at.z - c.Point.Z * 1000) * c.Values["brace.z"];
                }
            }

            return null;
        }

        const double Close = 0.5;
        var made = Plate();
        var sign = 1;
        if (Math.Abs(made.Width - width) > Close)
        {
            sign = -1;
            Set(("Projection1", -side), ("Projection2", -side));
            made = Plate();
        }

        // A folga leva os parafusos junto e a chapa cresce até o apoio; o que sobra sai no comprimento, abaixo.
        var (away, gap) = (0.0, c.Values["plate.gap"] * 1000);
        if (c.Values.TryGetValue("bolt.at", out var target))
        {
            away = target * 1000 - (Bolts() ?? double.NaN);
            for (var pass = 0; pass < 5 && Math.Abs(away) > 0.1; pass++)
            {
                gap += away;
                Set(("DistBtwBeams", gap));
                away = target * 1000 - (Bolts() ?? double.NaN);
            }

            // O Revit centra a chapa na aba parafusada, e o cálculo, no eixo da cantoneira: para que lado ela anda, diz o comprimento que sai.
            if (c.Values.TryGetValue("bolt.1.z", out var shift) && Math.Abs(shift *= 1000) > Close)
            {
                void Shift(double by) => Set(("Projection1", sign * side + by), ("Projection2", sign * side - by));
                Shift(shift);
                var one = Plate();
                Shift(-shift);
                if (Math.Abs(one.Length - length) < Math.Abs(Plate().Length - length))
                    Shift(shift);
            }

            made = Plate();
        }

        // Perto o bastante para as iguais saírem numa linha só da lista, que arredonda ao milímetro. Com os parafusos no lugar a chapa já encosta no
        // apoio: embaixo da terça inclinada ela sai uns 2 mm maior ou menor, e esticada até a medida do cálculo entraria na mesa.
        var trim = 0.0;
        var slack = target > 0 ? 3 : Close;
        for (var pass = 0; pass < 10 && !(target > 0 && Math.Abs(made.Length - length) > Close) && Math.Abs(made.Width - width) <= Close && Math.Abs(made.Length - length) > 0.02; pass++)
        {
            trim += length - made.Length;
            Set(("Projection4", trim));
            made = Plate();
        }

        return Math.Abs(made.Width - width) > Close || Math.Abs(made.Length - length) > slack
            ? $"a cartela saiu com {made.Length:0} x {made.Width:0} mm, e o cálculo pede {length:0} x {width:0}: acerte no Revit."
            : !(Math.Abs(away) <= Close) ? $"os parafusos da cartela saíram a {Math.Abs(away):0} mm do lugar do cálculo, ao longo da diagonal: acerte no Revit." : null;
    }

    /// <summary>Corta na face vertical do pilar a ponta das diagonais soldadas nele, com o encurtamento nativo do aço do Revit; devolve o que aconteceu.</summary>
    private static string Cut(Document doc, IReadOnlyList<RevitBar> bars)
    {
        var refused = new SortedSet<string>(StringComparer.Ordinal);
        var done = 0;
        try
        {
            using var collector = new FilteredElementCollector(doc);
            var numbers = bars.Select(b => b.Id).ToHashSet();
            var here = collector.OfClass(typeof(FamilyInstance)).Where(e => BarNumbers.Of(e) is { } n && numbers.Contains(n)).ToDictionary(e => BarNumbers.Of(e)!.Value);
            using (var steel = new Transaction(doc, "Diagonais do Reação no aço do Revit"))
            {
                steel.Start();
                SteelElementProperties.AddFabricationInformationForRevitElements(doc, here.Values.Select(e => e.Id).ToList());
                steel.Commit();
            }

            using var transaction = Begin(doc, "Corte das diagonais no pilar");
            foreach (var bar in bars)
            {
                if (!here.TryGetValue(bar.Id, out var element) || Open(doc, element) is not { } beam)
                {
                    refused.Add($"{bar.Id}");
                    continue;
                }

                var (dx, dy) = ((bar.End.X - bar.Start.X) / bar.Length, (bar.End.Y - bar.Start.Y) / bar.Length);
                var flat = Math.Sqrt(dx * dx + dy * dy);
                foreach (var (tip, face, sign) in new[] { (bar.Start, bar.FaceAtStart, 1), (bar.End, bar.FaceAtEnd, -1) })
                {
                    if (face <= 0)
                        continue;
                    dynamic shortening = Activator.CreateInstance(Find("Autodesk.AdvanceSteel.Modelling.BeamShortening"))!;
                    beam.AddFeature(shortening);
                    // Ponto na face, em mm, e a normal para fora da barra.
                    shortening.Set(Make("Point3d", (tip.X + sign * dx * face) * 1000, (tip.Y + sign * dy * face) * 1000, tip.Z * 1000), Make("Vector3d", -sign * dx / flat, -sign * dy / flat, 0));
                    done++;
                }
            }

            ((dynamic)transaction).Commit();
            return $"{done} ponta(s) de diagonal cortada(s) na face do pilar.{(refused.Count > 0 ? $" O Revit não abriu as barras {string.Join(", ", refused)}: corte à mão." : "")}";
        }
        catch (Exception e) when (IsSteelFailure(e))
        {
            return $"As diagonais soldadas no pilar ficaram sem o corte na face dele, e a ponta entra no pilar: corte à mão. {(e as TargetInvocationException)?.InnerException?.Message ?? e.Message}";
        }
    }

    internal static dynamic Make(string type, double x, double y, double z) => Activator.CreateInstance(Find($"Autodesk.AdvanceSteel.Geometry.{type}"), x, y, z)!;

    internal static IDisposable Begin(Document doc, string name) => (IDisposable)Activator.CreateInstance(Find("Autodesk.SteelConnectionsDB.FabricationTransaction"), doc, false, name)!;

    /// <summary>O objeto do aço do Revit por trás da ligação ou da barra; só dentro de <see cref="Begin"/>.</summary>
    internal static dynamic? Open(Document doc, Element element)
    {
        using var reference = new Reference(element);
        var id = SteelElementProperties.GetFabricationUniqueID(doc, reference);
        dynamic manager = Find("Autodesk.AdvanceSteel.DocumentManagement.DocumentManager").GetMethod("GetCurrentDocument", Type.EmptyTypes)!.Invoke(null, null)!;
        object handle = manager.CurrentDatabase.getUidDictionary().GetHandle(id);
        return Find("Autodesk.AdvanceSteel.CADAccess.FilerObject").GetMethod("GetFilerObjectByHandle", [handle.GetType()])!.Invoke(null, [handle]);
    }

    internal static bool IsSteelFailure(Exception e) => e is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or TargetInvocationException or MissingMemberException or TypeLoadException
        or InvalidOperationException or NullReferenceException or System.Runtime.InteropServices.ExternalException or Autodesk.Revit.Exceptions.ApplicationException;

    internal static Type Find(string type) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(type)).FirstOrDefault(t => t is not null)
        ?? throw new TypeLoadException($"o Revit não carregou {type}");
}
