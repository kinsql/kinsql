using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Ssh;

namespace KinSQL.Desktop.Localization;

internal sealed class EnglishTexts : Texts
{
    protected override (string Group, string Decimal) Separators => (",", ".");

    public override string Engine => "Database engine";
    public override string Host => "Host";
    public override string Port => "Port";
    public override string User => "User";
    public override string Password => "Password";
    public override string Database => "Database";
    public override string EncryptionVerified => "Encrypted, certificate verified";
    public override string EncryptionRequired => "Encrypted";
    public override string EncryptionPreferred => "Encrypted if available";
    public override string Connect => "Connect";
    public override string EncryptionLabel => "Encryption";
    public override string HostNeeded => "The host is needed.";
    public override string Disconnect => "Disconnect";
    public override string Run => "Run";
    public override string Cancel => "Cancel";

    public override string NotConnected => "Not connected";
    public override string Connecting => "Connecting…";
    public override string Connected => "Connected";
    public override string InvalidPort => "The port is not valid.";
    public override string ReadOnly => "Read-only";
    public override string Encrypted => "encrypted";
    public override string NotEncrypted => "NOT ENCRYPTED";
    public override string ServerTooOld => "The server is too old to refuse changes. MySQL 5.7, MariaDB 10.0 or PostgreSQL 12 is needed.";
    public override string ServerUnsafe => "The server does not refuse changes in a read-only transaction. No connection was made.";
    public override string CannotConnect(string reason) => $"Cannot connect: {reason}";

    public override string Running(long rows, TimeSpan elapsed) => $"Running…  {Number(rows)} rows  ·  {Seconds(elapsed)}";
    public override string Canceling(long rows, TimeSpan elapsed) => $"Canceling…  {Number(rows)} rows  ·  {Seconds(elapsed)}";
    public override string Rows(long rows, TimeSpan elapsed) => $"{Number(rows)} rows in {Seconds(elapsed)}";

    public override string Outcome(QueryOutcome outcome, string rows, string error) => outcome switch
    {
        QueryOutcome.Complete => rows,
        QueryOutcome.Canceled => $"Canceled. Incomplete result: {rows}",
        QueryOutcome.TooLarge => $"The space for temporary data ran out. Incomplete result: {rows}",
        QueryOutcome.Unknown => $"The connection was lost while canceling. The query may still be running in the server. Incomplete result: {rows}\n{error}",
        _ => $"Error: {error}\nIncomplete result: {rows}",
    };

    public override string Refused(Refusal refusal) => refusal.Reason switch
    {
        RefusalReason.Empty => "There is no query to run.",
        RefusalReason.SeveralStatements => "Only one query can run at a time.",
        RefusalReason.ControlCharacters => "The query has control characters.",
        RefusalReason.ExecutableComment => "The connection is read-only and does not allow comments that the server runs, like /*! … */.",
        RefusalReason.WritesFile => "The connection is read-only and does not allow writing files in the server.",
        RefusalReason.LocksRows => "The connection is read-only and does not allow locking rows.",
        RefusalReason.HasEffects => $"The connection is read-only and does not allow {refusal.Word}, which changes the server.",
        RefusalReason.TransactionControl => $"{refusal.Word} controls transactions in a way that is not supported. Plain BEGIN, COMMIT and ROLLBACK are, and the buttons.",
        RefusalReason.CommitsTransaction => "The server would save the open transaction before running this statement. Commit it or roll it back first.",
        RefusalReason.ReadOnlyConnection => "The connection is read-only.",
        RefusalReason.NotSupported => $"{refusal.Word} is not supported here.",
        _ => refusal.Word.Length > 0
            ? $"The connection is read-only and does not allow {refusal.Word}."
            : "The connection is read-only and does not allow this statement.",
    };

    public override string Results => "Results";
    public override string ResultsSize(long rows, int columns) => $"{Number(rows)} rows, {columns} columns";
    public override string Cell(long row, string column, string value) => $"Row {row}, {column}: {value}";

    public override string NothingHere => "Nothing here";
    public override string ChooseConnection => "Choose a connection for this tab.";
    public override string NewConnection => "New connection";
    public override string EditConnection => "Edit connection";
    public override string ConnectionName => "Name";
    public override string Environment => "Environment";
    public override string Development => "Development";
    public override string Staging => "Staging";
    public override string Production => "Production";
    public override string DatabaseFile => "Database file";
    public override string Browse => "Browse…";
    public override string Save => "Save";
    public override string GoBack => "Cancel";
    public override string Edit => "Edit…";
    public override string Delete => "Delete";
    public override string Replace => "Replace";
    public override string NameNeeded => "A name is needed.";
    public override string DatabaseNeeded => "The database file is needed.";
    public override string NewQuery => "New query";
    public override string ViewRows => "View rows";
    public override string CopyName => "Copy name";
    public override string Refresh => "Refresh";
    public override string Filter => "Filter tables";
    public override string Explorer => "Explorer";
    public override string Saved => "Saved";
    public override string History => "History";
    public override string Search => "Search";
    public override string ClearHistory => "Clear history";
    public override string ClearHistoryQuestion => "The whole history will be deleted.";
    public override string RunAll => "Run all";
    public override string SaveQuery => "Save query";
    public override string OpenFile => "Open file…";
    public override string CloseTab => "Close tab";
    public override string RunningQuestion(string tab) => $"{tab} is still running. It will be canceled.";
    public override string Stopped => "Canceled.";
    public override string DefaultSchema => "Default schema";
    public override string NoConnection => "No connection";
    public override string NoTabs => "No open queries";
    public override string FindText => "Find";
    public override string NewerData => "The local data was made by a later version of KinSQL. Tabs, history and connections are not saved.";
    public override string OtherWindow => "Another KinSQL is open. The tabs of this window are not saved.";
    public override string CannotUseData(string reason) => $"The local data cannot be used, so nothing is saved: {reason}";
    public override string CannotSave(string reason) => $"Cannot save the local data: {reason}";
    public override string CannotOpenFile(string reason) => $"Cannot open the file: {reason}";
    public override string FileTooLarge => "it is too large to edit.";
    public override string QueryTitle(int number) => $"Query {number}";
    public override string DeleteConnection(string name) => $"The connection {name} will be deleted from KinSQL. The database does not change.";
    public override string DeleteQuery(string name) => $"The saved query {name} will be deleted.";
    public override string ReplaceQuery(string name) => $"There is already a saved query with the name {name}.";
    public override string ConnectTo(string name) => $"Connect to {name}";
    public override string NoMatches => "No results";

    public override string SavePassword => "Save in the password store of the system";
    public override string NoStore => "This system has no password store, so passwords are asked for each time.";
    public override string Trust => "Trust";
    public override string ForgetHosts => "Forget SSH servers";
    public override string ForgetHostsQuestion => "The keys of the SSH servers of this connection will be forgotten. The next time, each server has to be accepted again.";
    public override string SshTunnel => "SSH tunnel";
    public override string UseSsh => "Connect through an SSH server";
    public override string UseJump => "Reach it through another SSH server first";
    public override string SshLoginLabel => "Sign in with";
    public override string SshKey => "Key file";
    public override string SshAgent => "SSH agent";
    public override string Certificates => "Certificates";
    public override string AuthorityFile => "Certificate of the authority (PEM)";
    public override string CertificateFile => "Certificate of the user (PEM)";
    public override string CertificateKeyFile => "Key of that certificate (PEM)";
    public override string SshIncomplete => "The SSH server needs a host, a valid port, a user and, to sign in with a key, its file.";
    public override string CertificateIncomplete => "A certificate of the user needs its key, and the key needs its certificate.";
    public override string FileMissing(string file) => $"There is no file {file}";
    public override string PasswordOf(string who) => $"Password of {who}";
    public override string PassphraseOf(string file) => $"Passphrase of the key {file}";
    public override string TrustQuestion(HostKey key) => $"The SSH server {key.Host}:{key.Port} is not known.\n\n{key.Type}\n{key.Fingerprint}\n\nCompare it with the one that the administrator gives. If it is different, somebody could be reading the connection.";
    public override string HostNotTrusted(HostKey key) => $"The SSH server {key.Host} was not accepted.";
    public override string HostChanged(HostKey key) => $"THE KEY OF THE SSH SERVER {key.Host} HAS CHANGED. Somebody could be in the middle of the connection, so it was not made. New key: {key.Fingerprint}. If the administrator confirms the change, use Forget SSH servers, or correct the known_hosts file of OpenSSH.";
    public override string Copy => "Copy";
    public override string EditCell => "Edit value";
    public override string SetNull => "Set to NULL";
    public override string AddRow => "Add row";
    public override string DeleteRow => "Delete row";
    public override string KeepRow => "Do not delete row";
    public override string DefaultValue => "auto";
    public override string SaveChanges => "Save changes";
    public override string DiscardEdits => "Discard changes";
    public override string GoOn => "Continue";
    public override string CloseAnyway => "Close anyway";
    public override string Writing => "Changes allowed";
    public override string AllowWriting => "Allow changes";
    public override string StopWriting => "Back to read-only";
    public override string Begin => "Begin transaction";
    public override string BeginTip => "Without a transaction, each statement is saved when it ends.";
    public override string Commit => "Commit";
    public override string Rollback => "Roll back";
    public override string Understood => "Understood";
    public override string TransactionOpen => "Open transaction";
    public override string TransactionLost => "Transaction ended";
    public override string TransactionStarted => "Transaction started. Nothing is saved until it is committed.";
    public override string TransactionSaved => "Transaction committed: the changes are saved.";
    public override string TransactionUndone => "Transaction rolled back: nothing was saved.";
    public override string NoTransaction => "There is no open transaction.";
    public override string NotAllUndone => "The transaction was rolled back, but some tables cannot undo changes, and there they were SAVED. MyISAM tables are like that.";
    public override string StateLost => "The connection was lost, and with it its settings and temporary tables. The statement did not run. The next one uses a new connection.";
    public override string SavingEdits => "Saving changes…";
    public override string EditsCanceled => "Canceled. No change was saved.";
    public override string CommitUnknown(string error) => $"THE CONNECTION WAS LOST WHILE SAVING. It is not known whether the changes were saved. Check it before trying again.\n{error}";
    public override string CommitFailed(bool isOpen, string error) => isOpen ? $"The server did not save the transaction, and it is still open: {error}" : $"The server refused to save, and undid everything: {error}";
    public override string LostTransaction(TransactionState state, string error) => (state == TransactionState.Ended ? "A statement ended the transaction from inside. What was done before it may be saved: check it." : "The transaction was lost before being committed. The server undoes it, except in tables that cannot undo, like MyISAM.") + (error.Length > 0 ? $"\n{error}" : "");
    public override string EditsFailed(string error) => $"No change was saved: {error}";
    public override string EditsNotUndone(string error) => $"The changes were undone, but some table cannot undo, and there they are SAVED. Check it.\n{error}";
    public override string KeptInAnotherWay(IReadOnlyList<KeptValue> values) =>
        "The server keeps some values in another way: " + string.Join(", ", values.Take(5).Select(value => $"{value.Column} {value.Written ?? "NULL"} → {value.Kept ?? "NULL"}")) + (values.Count > 5 ? $" and {values.Count - 5} more." : ".");
    public override string RunAgainToEdit => "The connection of these rows was closed. To edit them, the query has to run again.";
    public override string EditsSaved(int count) => count == 1 ? "1 change saved." : $"{Number(count)} changes saved.";
    public override string EditsInTransaction(int count) => $"{Number(count)} changes made in the open transaction. They are saved when it is committed.";
    public override string PendingEdits(int count) => count == 1 ? "1 change not saved" : $"{Number(count)} changes not saved";
    public override string DiscardEditsQuestion(int count) => count == 1 ? "1 change to the rows is not saved, and will be lost." : $"{Number(count)} changes to the rows are not saved, and will be lost.";
    public override string OpenTransactionQuestion(string tab) => $"{tab} has an open transaction. Its changes will be undone.";
    public override string AllowWritingQuestion(string name) => $"{name} is PRODUCTION. Its tabs will be able to change data, and each change will ask for confirmation. It goes back to read-only when KinSQL closes.";
    public override string ConfirmEdits(int count, string name, bool isProduction) => $"{(isProduction ? "PRODUCTION. " : "")}{(count == 1 ? "1 change" : $"{Number(count)} changes")} in {name}. All of them are made, or none:";
    public override string ConfirmWrites(int count, string name, bool isProduction, bool isBroad) => $"{(isProduction ? "PRODUCTION. " : "")}{(count == 1 ? "1 statement changes" : $"{Number(count)} statements change")} {name}.{(isBroad ? " There is one that deletes an object or changes ALL the rows of a table." : "")}";
    public override string HiddenWrite(string name) => $"This query changes data in {name}, and the server refused it as a read. Nothing was done yet.";
    public override string Conflict(ConflictReason reason, long row, string detail) => "No change was saved. " + reason switch { ConflictReason.Gone => $"Row {Number(row)} is not in the server any more, or its key changed.", ConflictReason.Changed => $"Somebody changed {detail} of row {Number(row)} after it was read. Run the query again to see it.", _ => $"The change of row {Number(row)} would affect {detail} rows and not 1." };
    public override string NotEditable(NotEditableReason reason) => "These rows cannot be edited: " + reason switch { NotEditableReason.NoKey => "the table has no primary or unique key.", NotEditableReason.KeyNotShown => "the key of the table is not in the result.", NotEditableReason.CannotUndo => "the engine of the table cannot undo changes.", _ => "they are not directly the ones of one table." };
    private const string MayRemain = "Part of what the statement did may be SAVED: check it.";

    public override string WriteOutcome(QueryOutcome outcome, QueryRun run, long? rows, TransactionState transaction, string error)
    {
        var done = (run.Affected is { } affected ? $"{Number(affected)} rows changed" : "Done") + $" in {Seconds(run.Elapsed)}"
            + (rows is { } count ? $"  ·  {Number(count)} rows" : "") + (run.IsTruncated ? "  ·  not all the rows are shown" : "")
            + (run.MoreResults > 0 ? $"  ·  {run.MoreResults} more results are not shown" : "");
        return outcome switch
        {
            QueryOutcome.Complete => transaction switch
            {
                TransactionState.Open => $"{done}. Not saved until the transaction is committed.",
                TransactionState.Ended => $"{done}. {LostTransaction(transaction, "")}",
                _ => $"{done}. Saved.",
            },
            QueryOutcome.Canceled => "Canceled. The server confirmed that it stopped" + run.WasUndone switch
            {
                true => ", and undid what the statement had done.",
                false => $". {MayRemain}",
                null => ". What the statement had done was undone, except in tables that cannot undo, like MyISAM.",
            },
            QueryOutcome.Failed when run.WasUndone == false => $"Error: {error}\n{MayRemain}",
            QueryOutcome.Unknown => CommitUnknown(error),
            _ => $"Error: {error}",
        };
    }
    public override string Kind(SuggestionKind kind) => kind switch
    {
        SuggestionKind.Table => "table",
        SuggestionKind.View => "view",
        SuggestionKind.Schema => "schema",
        SuggestionKind.Alias => "table",
        SuggestionKind.Function => "function",
        _ => "",
    };

    public override string ExportResult => "Export…";
    public override string Export => "Export";
    public override string ExportTip => "Runs the query again and writes all its rows to a file";
    public override string ExportTable => "Export table…";
    public override string ImportCsv => "Import CSV…";
    public override string Import => "Import";
    public override string RunFile => "Run SQL file…";
    public override string ChooseFile => "Choose file…";
    public override string Format => "Format";
    public override string Separator => "Separator";
    public override string Comma => "Comma ,";
    public override string Semicolon => "Semicolon ;";
    public override string TabCharacter => "Tab";
    public override string WithHeader => "First row with the names of the columns";
    public override string ForExcel => "Mark as UTF-8, for Excel";
    public override string TargetTable => "Table for the INSERT statements";
    public override string TableNeeded => "The name of the table is missing.";
    public override string Encoding => "Encoding";
    public override string FirstRowHasNames => "The first row has the names of the columns";
    public override string EmptyIsNull => "An empty value is NULL";
    public override string WhereItGoes => "Where each value goes:";
    public override string LeftOut => "(left out)";
    public override string NoColumns => "No column was chosen.";
    public override string FileIsEmpty => "The file has nothing to run or import.";
    public override string NotUtf8 => "The file is not UTF-8. For a CSV, another encoding can be chosen.";
    public override string ColumnNumber(int number) => $"Column {number}";
    public override string ColumnTwice(string name) => $"The column {name} was chosen twice.";
    public override string ColumnIsGenerated(string name) => $"The server calculates {name}, so it cannot be written.";
    public override string AllOrNothing => "All or nothing: an error undoes everything";
    public override string StopAtError => "As the file says: an error stops it, and what was done stays";
    public override string LeaveWrongRows => "Save the good rows, and leave the wrong ones in another file";
    public override string ScriptCannotUndo => "The file has statements that the server saves at once, like CREATE TABLE in MySQL, so it cannot be all or nothing.";
    public override string TableCannotUndo => "The engine of the table cannot undo changes, so it cannot be all or nothing.";
    public override string StoppingFile => "Canceling…";
    public override string ReadingFile(long percent) => $"Reading the file, nothing runs yet: {percent} %";
    public override string Exporting(long rows, long bytes, TimeSpan elapsed) => $"Exporting: {Number(rows)} rows, {Size(bytes)}, {Seconds(elapsed)}";
    public override string Exported(long rows, long bytes, TimeSpan elapsed, string path) => $"{Number(rows)} rows exported ({Size(bytes)}) in {Seconds(elapsed)} to {path}";
    public override string ExportCanceled => "Canceled. No file was left.";
    public override string ExportFailed(string error) => $"No file was left: {error}";
    public override string ImportQuestion(string file, string table, string connection, bool isProduction) => $"{(isProduction ? "PRODUCTION. " : "")}{file} → {table} in {connection}";
    public override string ImportNote(string file, string table) => $"-- Imported {file} into {table}";
    public override string RunFileNote(string file) => $"-- Ran {file}";
    public override string RunFileQuestion(string file, string connection, string schema, bool isProduction, ScriptSummary summary) =>
        $"{(isProduction ? "PRODUCTION. " : "")}{file} has {Number(summary.Statements)} statements for {connection}{(schema.Length > 0 ? $", {schema}" : "")}."
        + (summary.Broad > 0 ? $" {Number(summary.Broad)} of them delete an object or change ALL the rows of a table." : "");

    private string Things(bool isRows, long count) => isRows ? $"{Number(count)} rows" : $"{Number(count)} statements";

    public override string Importing(bool isRows, long done, long rejected, long percent, TimeSpan elapsed) =>
        $"{percent} %: {Things(isRows, done)}{(rejected > 0 ? $", {Number(rejected)} not accepted" : "")}, {Seconds(elapsed)}";

    public override string Imported(bool isRows, ImportResult result, long rejected, string rejectedPath, TimeSpan elapsed, string error) =>
        result.Outcome switch
        {
            ImportOutcome.Complete => $"{Things(isRows, result.Saved)} {(isRows ? "imported" : "run")} in {Seconds(elapsed)}. Saved.",
            ImportOutcome.Canceled => $"Canceled. {SavedPart(isRows, result)}",
            ImportOutcome.Unknown => $"THE CONNECTION WAS LOST WHILE SAVING. {SavedPart(isRows, result)} It is not known whether the next {Number(Math.Max(1, result.Doubtful))} were saved. Check it before trying again.\n{error}",
            _ => $"It stopped{(result.Line > 0 ? $" at line {Number(result.Line)}" : "")}. {SavedPart(isRows, result)}\n{error}",
        } + (rejected > 0 ? $"\n{Number(rejected)} rows were not accepted. They are in {rejectedPath}, with the reason of each one." : "");

    private string SavedPart(bool isRows, ImportResult result) => result.Saved == 0 ? "Nothing was saved." : $"{Things(isRows, result.Saved)} are SAVED.";

    public override string About => "About KinSQL";
    public override string AboutText => "Free and open source, under the Mozilla Public License 2.0. No account and no telemetry.";
    public override string Licenses => "Licenses:";
    public override string FindUpdate => "Look for a later version";
    public override string UpdateNote => "Looking for a version connects to github.com. It never happens by itself.";
    public override string NotInstalled(string address) => $"This copy was not installed with the installer, so it is updated by hand from {address}";
    public override string UpdateFailed(string error) => $"The update did not work, and nothing changed: {error}";
    public override string FindingUpdate => "Looking…";
    public override string IsLastVersion => "This is the last version.";
    public override string UpdateFound(string version) => $"Version {version} is available.";
    public override string DownloadUpdate => "Download it";
    public override string DownloadingUpdate(int percent) => $"Downloading: {percent} %";
    public override string UpdateReady => "It is downloaded. It is installed when KinSQL restarts.";
    public override string RestartNow => "Restart now";
}
