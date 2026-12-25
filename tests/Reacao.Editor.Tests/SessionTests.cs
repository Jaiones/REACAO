using Reacao.Core.IO;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

public sealed class SessionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("reacao-session-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string FrameFile()
    {
        var path = Path.Combine(_dir, "portico.reacao");
        ModelFile.Save(SampleModels.Frame(), path);
        return path;
    }

    /// <summary>
    /// Salvar por cima de um arquivo de formato anterior guarda antes o original ao lado (nome.formato-NN.reacao), uma
    /// vez só: se a atualização tiver defeito, o projeto do usuário continua no disco.
    /// </summary>
    [Fact]
    public void Saving_over_an_older_format_keeps_the_original()
    {
        var path = FrameFile();
        var old = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        old["format"] = 40;
        var original = old.ToJsonString();
        File.WriteAllText(path, original);

        var s = new DocumentSession();
        s.Open(path);
        s.History.Execute(ModelEdits.MoveNodes([2], 0, 0, 1));
        s.Save();
        var backup = DocumentSession.BackupPath(path, 40);
        Assert.Equal(backup, s.LastBackup);
        Assert.Equal(Path.Combine(_dir, "portico.formato-40.reacao"), backup);
        Assert.Equal(original, File.ReadAllText(backup));
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", File.ReadAllText(path));

        // O segundo Salvar já grava sobre o formato atual: nenhuma cópia nova, e a guardada fica como estava.
        s.History.Execute(ModelEdits.MoveNodes([2], 0, 0, 1));
        s.Save();
        Assert.Null(s.LastBackup);
        Assert.Equal(original, File.ReadAllText(backup));

        // Arquivo já no formato atual não ganha cópia.
        var current = new DocumentSession();
        current.Open(path);
        current.Save();
        Assert.Null(current.LastBackup);
        Assert.Single(Directory.GetFiles(_dir, "*.formato-*"));
    }

    [Fact]
    public void New_session_is_clean_and_untitled()
    {
        var s = new DocumentSession();
        Assert.Null(s.FilePath);
        Assert.False(s.IsDirty);
        Assert.Empty(s.Document.Nodes);
    }

    [Fact]
    public void Open_edit_save_and_reopen()
    {
        var path = FrameFile();
        var s = new DocumentSession();
        s.Open(path);
        Assert.Equal("portico", s.FileName);
        Assert.False(s.IsDirty);
        Assert.Equal(3, s.Document.Members.Count);

        s.History.Execute(ModelEdits.MoveNodes([2, 3], 0, 0, 1));
        Assert.True(s.IsDirty);
        s.History.Undo();
        Assert.False(s.IsDirty);          // voltar ao estado salvo limpa o indicador
        s.History.Redo();
        Assert.True(s.IsDirty);

        s.Save();
        Assert.False(s.IsDirty);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

        var again = new DocumentSession();
        again.Open(path);
        Assert.Equal(4.0, again.Document.Nodes[2].Z, 12);
        Assert.False(again.History.CanUndo);
    }

    [Fact]
    public void Save_as_changes_the_file_and_untitled_save_needs_a_path()
    {
        var s = new DocumentSession();
        Assert.Throws<InvalidOperationException>(() => s.Save());
        s.History.Execute(ModelEdits.AddNode(1, 2, 3));
        var path = Path.Combine(_dir, "novo.reacao");
        s.Save(path);
        Assert.Equal(path, s.FilePath);
        Assert.False(s.IsDirty);
        Assert.Contains("\"nodes\"", File.ReadAllText(path));
    }

    [Fact]
    public void Undo_after_save_marks_dirty_again()
    {
        var s = new DocumentSession();
        s.Open(FrameFile());
        s.History.Execute(ModelEdits.MoveNodes([2], 1, 0, 0));
        s.Save();
        s.History.Undo();
        Assert.True(s.IsDirty);
    }

    [Fact]
    public void Invalid_file_raises_a_clear_error_and_keeps_the_current_project()
    {
        var bad = Path.Combine(_dir, "ruim.reacao");
        File.WriteAllText(bad, "{ \"format\": 99 }");
        var s = new DocumentSession();
        s.Open(FrameFile());
        var e = Assert.Throws<InvalidDataException>(() => s.Open(bad));
        Assert.Contains("versão mais nova", e.Message);
        Assert.Equal("portico", s.FileName);
        Assert.Equal(3, s.Document.Members.Count);
    }

    [Fact]
    public void Failed_save_keeps_the_previous_file_and_leaves_no_temporary()
    {
        var target = Path.Combine(_dir, "pasta.reacao");
        Directory.CreateDirectory(target); // o destino é uma pasta: a troca falha depois de gravar o temporário
        var s = new DocumentSession();
        s.Open(FrameFile());
        Assert.ThrowsAny<IOException>(() => s.Save(target));
        Assert.True(Directory.Exists(target));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp", SearchOption.AllDirectories));
        Assert.Equal("portico", s.FileName);

        var original = Path.Combine(_dir, "portico.reacao");
        var before = File.ReadAllText(original);
        DocumentSession.WriteSafely(original, before + " ");
        Assert.Equal(before + " ", File.ReadAllText(original));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void Save_refuses_a_model_the_file_could_not_reopen_and_keeps_the_previous_file()
    {
        var path = FrameFile();
        var before = File.ReadAllText(path);
        var s = new DocumentSession();
        s.Open(path);
        // Vizinho com dois pontos: o modelo aceita, a leitura do arquivo recusa.
        s.History.Execute(new EditCommand("teste", d => d with { NeighborBuildings = [new Reacao.Core.Model.NeighborBuilding([new(0, 0, 0), new(1, 0, 0)], 5)] }));

        var e = Assert.Throws<InvalidDataException>(() => s.Save());
        Assert.Contains("não foi salvo", e.Message);
        Assert.Equal(before, File.ReadAllText(path));
        Assert.True(s.IsDirty);
    }

    [Fact]
    public void Example_from_text_opens_untitled_and_clean()
    {
        var s = new DocumentSession();
        s.OpenJson(ModelFile.ToJson(SampleModels.Frame()));
        Assert.Null(s.FilePath);
        Assert.False(s.IsDirty);
        Assert.Equal(4, s.Document.Nodes.Count);
    }

    [Fact]
    public void Changed_is_raised_on_edits_and_file_operations()
    {
        var s = new DocumentSession();
        var count = 0;
        s.Changed += (_, _) => count++;
        s.History.Execute(ModelEdits.AddNode(0, 0, 0));
        s.Save(Path.Combine(_dir, "x.reacao"));
        s.New();
        Assert.True(count >= 3);
    }
}
