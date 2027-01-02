using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Connections;
using KinSQL.Desktop.Queries;
using KinSQL.Desktop.Shell;
using KinSQL.Desktop.Storage;
using KinSQL.Desktop.Transfer;

namespace KinSQL.Tests;

/// <summary>Somebody who answers what the test says.</summary>
internal sealed class Person : IDialogs
{
    public bool Accepts { get; set; } = true;
    public Dictionary<string, string> Passwords { get; } = [];
    public List<string> Questions { get; } = [];
    public List<string> Problems { get; } = [];
    public List<string> Asked { get; } = [];

    /// <summary>What is written in the form of a connection.</summary>
    public Func<ProfileRequest, Task<ProfileAnswer?>>? Edits { get; set; }
    public Task<ProfileAnswer?> EditProfileAsync(ProfileRequest request) => Edits?.Invoke(request) ?? Task.FromResult<ProfileAnswer?>(null);
    public Task<RowLink?> ChooseLinkAsync(LinkRequest request) => Task.FromResult<RowLink?>(null);
    public Task<string?> AskNameAsync(string title, string name) => Task.FromResult<string?>(name);

    /// <summary>The SQL that was shown to be confirmed.</summary>
    public List<string> Shown { get; } = [];

    public Task<bool> ConfirmSqlAsync(string question, string sql, string action, bool isDanger, string title = "")
    {
        Shown.Add(sql);
        return ConfirmAsync(question, action);
    }

    /// <summary>The values that are written, by the name of the parameter. Null goes back.</summary>
    public Func<ParameterValue, ParameterValue>? Writes { get; set; }
    public List<ParametersRequest> Requests { get; } = [];

    public Task<IReadOnlyList<ParameterValue>?> AskParametersAsync(ParametersRequest request)
    {
        Requests.Add(request);
        return Task.FromResult<IReadOnlyList<ParameterValue>?>(Writes == null ? null : [.. request.Known.Select(Writes)]);
    }

    /// <summary>What is written in the form of a snippet, and why it was not accepted.</summary>
    public Func<Snippet, Snippet>? Snippet { get; set; }

    public Task<Snippet?> EditSnippetAsync(Snippet snippet, Func<Snippet, string?> check)
    {
        var written = Snippet?.Invoke(snippet);
        if (written == null || check(written) is not { } problem) return Task.FromResult(written);
        Problems.Add(problem);
        return Task.FromResult<Snippet?>(null);
    }

    public ReviewAnswer Reviewed { get; set; } = ReviewAnswer.Yes;
    public List<ReviewRequest> Reviews { get; } = [];

    public Task<ReviewAnswer> ReviewAsync(ReviewRequest request)
    {
        Reviews.Add(request);
        return Task.FromResult(Accepts ? Reviewed : ReviewAnswer.No);
    }

    /// <summary>What is chosen when there is no condition, if it accepts.</summary>
    public WriteAnswer WholeTable { get; set; } = WriteAnswer.Yes;

    public async Task<WriteAnswer> ConfirmWholeTableAsync(string word, string table, string sql, Connection connection, bool canUndo, Func<Task<long?>> estimate)
    {
        await estimate();
        return await ConfirmSqlAsync($"{word} {table}", sql, "", false) ? canUndo ? WholeTable : WriteAnswer.Yes : WriteAnswer.No;
    }

    public Task<bool> ConfirmAsync(string question, string action)
    {
        Questions.Add(question);
        return Task.FromResult(Accepts);
    }

    public async Task<bool> AskSecretsAsync(string title, IReadOnlyList<NeededSecret> needed, IReadOnlyDictionary<string, string> known, bool canSave, string problem,
        Func<IReadOnlyDictionary<string, string>, bool, CancellationToken, Task<string?>> attempt)
    {
        Asked.AddRange(needed.Select(secret => secret.Name));
        if (problem.Length > 0) Problems.Add(problem);
        var result = await attempt(needed.ToDictionary(secret => secret.Name, secret => Passwords.GetValueOrDefault(secret.Name, "")), canSave, CancellationToken.None);
        if (result != null) Problems.Add(result);
        return result == null;
    }

    // Files

    public ExportChoice? Export { get; set; }
    public ImportPolicy? Policy { get; set; }
    public string? File { get; set; }
    public Func<TableInfo, CsvChoice?>? Csv { get; set; }

    public Task<ExportChoice?> AskExportAsync(ExportRequest request) => Task.FromResult(Export == null ? null : Export with { Table = request.Table });

    public Task<ImportPolicy?> AskPolicyAsync(string question, bool canUndo, bool isDanger)
    {
        Questions.Add(question);
        return Task.FromResult(Policy);
    }

    public Task<CsvChoice?> AskCsvAsync(CsvRequest request)
    {
        Questions.Add(request.Target);
        return Task.FromResult(Csv?.Invoke(request.Table));
    }

    public TransferRequest? Transfer { get; private set; }

    public Task CheckTransferAsync(TransferRequest request)
    {
        Transfer = request;
        return Task.CompletedTask;
    }

    public Task<string?> PickFileAsync(string title, params IReadOnlyList<string> extensions) => Task.FromResult(File);
}
