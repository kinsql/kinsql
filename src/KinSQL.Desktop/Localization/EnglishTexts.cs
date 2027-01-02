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
    public override string Connect => "Connect";
    public override string HostNeeded => "The host is needed.";
    public override string Disconnect => "Disconnect";
    public override string Run => "Run";
    public override string Cancel => "Cancel";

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
        RefusalReason.NotGuarded => "With a transaction open, the server cannot guarantee that this query only reads. It did not run.",
        RefusalReason.ReadOnlyConnection => "The connection is read-only.",
        RefusalReason.OtherMarks => $"The query has parameters like :name and also {refusal.Word}, which would take the value of one of them. Use only parameters with a name.",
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
    public override string SshLoginLabel => "Sign in with";
    public override string SshAgent => "SSH agent";
    public override string Certificates => "Certificates";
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
    public override string ConfirmReads(int count, string name, string address, bool isProduction) =>
        $"{(isProduction ? "PRODUCTION. " : "")}With a transaction open, {name} ({address}) cannot guarantee that {(count == 1 ? "this query only reads" : $"these {Number(count)} queries only read")}: a function or a view can change data. {(count == 1 ? "It has" : "They have")} not run yet.";
    public override string NotReadAgain => "The rows were not read again: these are the ones from before the changes. To edit them, the query has to run again.";
    public override string Conflict(ConflictReason reason, long row, string detail) => "No change was saved. " + reason switch { ConflictReason.Gone => $"Row {Number(row)} is not in the server any more, or its key changed.", ConflictReason.Changed => $"Somebody changed {detail} of row {Number(row)} after it was read. Run the query again to see it.", _ => $"The change of row {Number(row)} would affect {detail} rows and not 1." };
    public override string NotEditable(NotEditableReason reason) => "These rows cannot be edited: " + reason switch { NotEditableReason.NoKey => "the table has no primary or unique key.", NotEditableReason.KeyNotShown => "the key of the table is not in the result.", NotEditableReason.CannotUndo => "the engine of the table cannot undo changes.", _ => "they are not directly the ones of one table." };
    private const string MayRemain = "Part of what the statement did may be SAVED: check it.";

    public override string WriteOutcome(QueryOutcome outcome, QueryRun run, long? rows, TransactionState transaction, string error)
    {
        var done = (run.Affected is { } affected ? $"{Number(affected)} rows changed" : "Done") + $" in {Duration(run.Elapsed)}"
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
        SuggestionKind.Snippet => "snippet",
        _ => "",
    };

    public override string ExportResult => "Export…";
    public override string Export => "Export";
    public override string ExportTip => "Writes to a file the loaded rows, or all of them by running the query again";
    public override string ExportTable => "Export table…";
    public override string ImportCsv => "Import CSV…";
    public override string Import => "Import";
    public override string RunFile => "Run SQL file…";
    public override string ChooseFile => "Choose file…";
    public override string Format => "Format";
    public override string Separator => "Separator";
    public override string TabCharacter => "Tab";
    public override string TableNeeded => "The name of the table is missing.";
    public override string Encoding => "Encoding";
    public override string FirstRowHasNames => "The first row has the names of the columns";
    public override string EmptyIsNull => "An empty value is NULL";
    public override string WhereItGoes => "Where each value goes:";
    public override string NoColumns => "No column was chosen.";
    public override string FileIsEmpty => "The file has nothing to run or import.";
    public override string FileHasParameters(string name, long line) => $"Nothing ran: the statement of line {Number(line)} has the parameter :{name}, and a file cannot ask for values. Open it in the editor, or turn parameters off in the preferences.";

    public override string ParametersTitle => "Values of the parameters";
    public override string Snippets => "Snippets";
    public override string SnippetCount(int count) => $"Snippets · {count}";
    public override string InsertSnippet => "Insert";
    public override string NewSnippet => "New snippet";
    public override string EditSnippet => "Edit snippet";
    public override string SaveAsSnippet => "Save as a snippet";
    public override string SnippetName => "Name";
    public override string SnippetEngine => "Engine";
    public override string AllEngines => "All the engines";
    public override string SnippetHelp => "${name} is a place to fill. After inserting it, the key Tab goes from one to the next.";
    public override string SnippetNeedsText => "The SQL is missing.";
    public override string SnippetTooLong(int most) => $"A snippet can have up to {Number(most)} characters.";
    public override string SnippetExists(string name) => $"There is already a snippet with the name {name} for this engine.";
    public override string SnippetHasSecret => "It seems to have a password, and snippets are saved as they are written. A parameter like :password can take its place.";
    public override string DeleteSnippet(string name) => $"The snippet {name} will be deleted.";
    public override string NoSnippets => "No snippets yet";
    public override string NoSnippetsText => "A snippet is a piece of SQL with a name. It is inserted from the suggestions of the editor or from the search, and it never runs by itself.";
    public override string ParametersSubtitle(int count, string connection, bool isProduction) => $"{(isProduction ? "PRODUCTION. " : "")}{(count == 1 ? "1 value" : $"{Number(count)} values")} for {connection}. Nothing has run yet.";
    public override string ParametersHelp => "Values are sent apart from the SQL, and are forgotten when the tab is closed. Shift+Enter writes a line break.";
    public override string ParameterName => "Name";
    public override string ParameterValue => "Value";
    public override string ParameterType => "Type";
    public override string Name(Core.Sql.ParameterType type) => type switch { Core.Sql.ParameterType.Integer => "whole number", Core.Sql.ParameterType.Decimal => "exact decimal", Core.Sql.ParameterType.Date => "date", Core.Sql.ParameterType.DateTime => "date and time", Core.Sql.ParameterType.Boolean => "true or false", _ => "text" };
    public override string HowToWrite(Core.Sql.ParameterType type) => type switch { Core.Sql.ParameterType.Integer => "42", Core.Sql.ParameterType.Decimal => "1234.50", Core.Sql.ParameterType.Date => "2026-12-31", Core.Sql.ParameterType.DateTime => "2026-12-31 23:59:59", Core.Sql.ParameterType.Boolean => "true", _ => "" };
    public override string WrongValue(string name, Core.Sql.ParameterType type) => $":{name} needs a {Name(type)}, written like {HowToWrite(type)}.";
    public override string TooManyDigits(string name) => $":{name} has more digits than can be sent without losing some.";
    public override string Confidential => "Confidential";
    public override string ConfidentialTip => "It is not shown here, in the confirmations or in the messages";
    public override string ConfidentialValue => "confidential";
    public override string NullTip => "No value, which is not the same as an empty text";
    public override string EmptyValue => "empty text";
    public override string Characters(int count) => $"{Number(count)} characters";
    public override string ParameterPlace => "A parameter can only be in the place of a value, and not of a name or of a word of SQL.";
    public override string ParameterNeedsType => "The server does not know the type of a parameter. Write it after the name, like :name::text.";
    public override string UseParameters => "Ask for the values of parameters";
    public override string UseParametersText => "What is written like :name is a parameter. If it is off, it is sent to the server as it is.";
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
    public override string Licenses => "Licenses";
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

    public override string Close => "Close";
    public override string Connections => "Connections";
    public override string Tools => "Tools";
    public override string Tables => "Tables";
    public override string Views => "Views";
    public override string Preferences => "Preferences";
    public override string SearchObjects => "Search objects…";
    public override string NoConnections => "No connections yet";
    public override string NoConnectionsText => "The databases that are saved appear here.";
    public override string Minimize => "Minimize";
    public override string Maximize => "Maximize";
    public override string RestoreSize => "Restore";
    public override string ShowSide => "Show or hide the connections";
    public override string Offline => "Not connected";
    public override string NoConnectionsShort => "No connections";
    public override string Position(int line, int column) => $"Ln {line}, Col {column}";
    public override string WelcomeTitle => "Connect your first database";
    public override string WelcomeText => "KinSQL connects directly from this computer to your server. No account is needed.";
    public override string ReadyTitle => "What comes next";
    public override string ReadyText => "Open a connection on the left, or start a query.";
    public override string PasteAddress => "Or paste a connection string";
    public override string PasteAddressText => "If it has the password, KinSQL separates it and asks whether to save it.";
    public override string AddressNotValid => "It is not a connection string like postgresql://user@server:5432/database.";
    public override string AddressExample => "postgresql://user@server:5432/database";
    public override string Continue => "Continue";
    public override string SearchOrRun => "Search or run a command";
    public override string FindObject => "Find a table, a column or an index";
    public override string GoToLastTab => "Go back to the last tab";
    public override string GoForward => "Go forward again";
    public override string FollowKey => "Go to the row that it refers to";
    public override string SeeReferring => "See the rows that refer to this one…";
    public override string KeysOfRow => "Foreign keys of this table";
    public override string ReferringTitle => "Rows that refer to this one";
    public override string FindKey => "Find a table or a column…";
    public override string NoKeys => "This table has no foreign keys.";
    public override string NothingRefers => "No foreign key refers to this table.";
    public override string ReferringNote => "Tables that this account cannot see are not in the list.";
    public override string SelectARow => "Select a row first.";
    public override string KeyNotSaved => "This row has a change in the key that is not saved yet.";
    public override string FollowTo(string table) => $"Go to its row in {table}";
    public override string FollowToOne(string tables) => $"Choose where to go: {tables}";
    public override string BackTo(string title) => $"Back to {title}";
    public override string KeyHasNull(string column, bool isReferred) => isReferred ? $"{column} is NULL, so no row refers to this one." : $"{column} is NULL, so it refers to no row.";
    public override string KeyNotExact(string column) => $"The value of {column} cannot be compared exactly, so nothing was looked for.";
    public override string KeyNotShown(string column) => $"{column} is part of the key, and it is not in these rows.";
    public override string KeyNoTarget(string table) => $"{table} does not exist, or this account cannot see it.";
    public override string SearchEverything => "Search the whole connection";
    public override string OpenSqlFile => "Open a SQL file";
    public override string AllShortcuts => "See all the shortcuts";

    public override string Page(Shell.PageKind kind) => kind switch
    {
        Shell.PageKind.Connections => "Connections",
        Shell.PageKind.History => "History",
        Shell.PageKind.Preferences => "Preferences",
        Shell.PageKind.Diagram => "Relational model",
        Shell.PageKind.Statistics => "Statistics",
        Shell.PageKind.Processes => "Processes",
        Shell.PageKind.Plan => "Query analysis",
        Shell.PageKind.Roles => "Roles and permissions",
        _ => "Backups",
    };

    public override string ShiftKey => "Shift";
    public override string SpaceKey => "Space";
    public override string RunQuery => "Run the query";
    public override string RunSelectionOrAll => "Run the selection or everything";
    public override string Stop => "Stop";
    public override string FormatSql => "Format the SQL";
    public override string FormatText => "Format";
    public override string NewQueryTab => "New query tab";
    public override string NextTab => "Next tab";
    public override string PreviousTab => "Previous tab";
    public override string ReviewChanges => "Review changes";
    public override string Connection => "Connection";
    public override string Schema => "Schema";
    public override string TransactionOpenText => "What was changed is only seen here until it is saved.";
    public override string StopTrying => "Stop trying";
    public override string ReconnectNow => "Reconnect now";
    public override string Previous => "Previous";
    public override string Next => "Next";
    public override string ResizeResults => "Size of the results";
    public override string FilterResults => "Filter results…";

    public override string ShowValue => "Show or hide the whole value";
    public override string SeeWholeValue => "See the whole value";
    public override string ResizeValue => "Width of the panel of the value";
    public override string CloseValue => "Close the panel of the value";
    public override string ValueOrRecord => "What the panel shows";
    public override string RecordWord => "Record";
    public override string NoCell => "No cell is selected";
    public override string NoCellText => "Here goes the whole value of the selected cell.";
    public override string ValueNotRead => "The value cannot be read";
    public override string PlainText => "Text";
    public override string LongText => "Long text";
    public override string OnlySpaces => "Only spaces";
    public override string EmptyText => "Empty text";
    public override string EmptyTextHelp => "It has 0 characters. It is not NULL.";
    public override string Binary => "Binary";
    public override string EmptyBinary => "Empty binary";
    public override string EmptyBinaryHelp => "It has 0 bytes. It is not NULL.";
    public override string NullHelp => "There is no value. It is not an empty text.";
    public override string NoValueYet => "Nothing is written here yet. The server decides the value when the row is saved.";
    public override string NotSavedYet => "Not saved";
    public override string NotSavedHelp => "This is the edited value. The server still has the one before.";
    public override string NotJson => "Not valid JSON";
    public override string JsonShape => "How the JSON is shown";
    public override string Indented => "Indented";
    public override string AsReceived => "Original";
    public override string CopyExact => "Copy the exact value";
    public override string CopyAsSeen => "Copy as it is seen";
    public override string SaveValue => "Save the value in a file";
    public override string CopiedWithNul => "Copied. It has the character NUL: many programs only paste what is before it.";
    public override string NotCopied => "The clipboard is not available";
    public override string TooLongToCopy => "Too large for the clipboard. It can be saved in a file.";
    public override string Saving => "Saving…";
    public override string PartWord => "Part";
    public override string PreviousPart => "Previous part";
    public override string NextPart => "Next part";
    public override string RowNumber(long row) => $"Row {Number(row)}";
    public override string Characters(long count) => count == 1 ? "1 character" : $"{Number(count)} characters";
    public override string ByteCount(long count) => count == 1 ? "1 byte" : $"{Number(count)} bytes";
    public override string NotJsonText(long line, long at) => $"It looks like JSON, but it stops being one at line {Number(line)}, byte {Number(at)}. It is shown as text.";
    public override string PartsCount(int count) => $"of {Number(count)}";
    public override string PartRange(long first, long last, long all) => $"Bytes {Number(first)}–{Number(last)} of {Number(all)}";
    public override string ValueSaved(string file) => $"Saved in {file}";

    public override string CopyError => "Copy error";
    public override string Messages => "Messages";
    public override string InProgress => "Running";
    public override string OneError => "1 error";
    public override string RowCount(long rows) => rows == 1 ? "1 row" : $"{Number(rows)} rows";
    public override string CanEditRows => "The rows can be edited: F2 or a double click on a cell.";
    public override string StatementDone => "Statement completed";
    public override string NothingYet => "The rows will be here";
    public override string NothingYetText(string run, string all) => $"Run the query with {run}, or everything with {all}.";
    public override string StillWorking => "The server is still working";
    public override string StillWorkingText => "There are no rows yet. Another tab can be used in the meantime: each one has its own session.";
    public override string ServerSession(int id) => $"Session {id} of the server";
    public override string NoRowsTitle => "The query returned no rows";
    public override string NoRowsText => "It ran without errors. No row meets its conditions.";
    public override string CanceledTitle => "The query was stopped";
    public override string FailedTitle => "The server did not accept the statement";
    public override string MissingColumn(string name) => $"The column «{name}» does not exist";
    public override string MissingTable(string name) => $"The table «{name}» does not exist";
    public override string WrongSyntax => "The SQL is not well written";
    public override string ErrorPlace(int line, int column) => $"Line {line}, column {column}.";
    public override string SimilarColumn(string table, string name) => $"The table {table} has a similar column: {name}.";
    public override string SimilarTable(string name) => $"There is a table with a similar name: {name}.";
    public override string ChangeTo(string name) => $"Change it to {name}";
    public override string GoToLine(int line) => $"Go to line {line}";
    public override string ServerAnswer => "Answer of the server";
    public override string ErrorCode => "Error code";
    public override string Range(long first, long last, long all) => $"{Number(first)}-{Number(last)} of {Number(all)}";
    public override string FilteredRange(long first, long last, long all, bool isCut) => $"{Number(first)}-{Number(last)} of {Number(all)}{(isCut ? "+" : "")} with the text";
    public override string TooLongToFormat => "The text is too long to format it. A part can be selected.";
    public override string LostConnection(string address) => $"The connection with {address} was lost";
    public override string TextIsSaved => "The SQL is saved in this computer.";
    public override string NothingWasOpen => "There was no open transaction.";
    public override string RowsOf(DateTimeOffset when) => $"Rows from {Moment(when)}";
    public override string NextTry(int seconds, int number, int all) => $"Next try in {seconds} s ({number} of {all}).";
    public override string Reconnecting => "Connecting again…";
    public override string NoMoreTries => "It is not trying to connect.";
    public override string RowsInCatalog => "Rows, as the catalog says";
    public override string Around(long rows) => $"≈ {Number(rows)}";
    public override string NotKnown => "Not known";
    public override string NoWhere(string word) => $"This {word} has no WHERE";
    public override string ChangesAll(string table) => $"It will change every row of {table}.";
    public override string DeletesAll(string table) => $"It will delete every row of {table}.";
    public override string WholeTableInTransaction => "In a transaction the result can be checked before choosing COMMIT or ROLLBACK. Until then, the rows are locked for other sessions.";
    public override string WholeTableAtOnce => "It is not possible to undo it from here.";
    public override string RunInTransaction => "Run in a transaction";
    public override string RunWithoutTransaction => "Run without a transaction";
    public override string PalettePlaceholder => "A table, a query or an action…";
    public override string PaletteMove => "move";
    public override string PaletteOther => "open in another tab";
    public override string PaletteActions => "only actions";
    public override string PaletteObjects => "columns and more";
    public override string ObjectsOf(string connection) => $"Objects of {connection}";
    public override string FoundIn(string kind, string table, string schema) => $"{kind} of {table} · {schema}";
    public override string Name(Core.Connections.FoundKind kind) => kind switch
    {
        Core.Connections.FoundKind.Table => TableWord,
        Core.Connections.FoundKind.View => ViewWord,
        Core.Connections.FoundKind.Column => "Column",
        Core.Connections.FoundKind.PrimaryKey => PrimaryKeyWord,
        Core.Connections.FoundKind.UniqueKey => "Unique key",
        Core.Connections.FoundKind.ForeignKey => ForeignKeyWord,
        Core.Connections.FoundKind.Function => "Function",
        Core.Connections.FoundKind.Aggregate => "Aggregate function",
        Core.Connections.FoundKind.WindowFunction => "Window function",
        Core.Connections.FoundKind.Procedure => "Procedure",
        Core.Connections.FoundKind.Trigger => "Trigger",
        Core.Connections.FoundKind.Sequence => "Sequence",
        Core.Connections.FoundKind.Event => "Event",
        _ => IndexWord,
    };
    public override string ShortName(Core.Connections.StoredKind kind) => kind switch
    {
        Core.Connections.StoredKind.Aggregate => "aggregate",
        Core.Connections.StoredKind.WindowFunction => "window",
        _ => Name(Core.Connections.FoundKind.Function + (int)kind),
    };
    public override string Names(Core.Connections.StoredKind kind) => kind switch
    {
        Core.Connections.StoredKind.Procedure => "Procedures",
        Core.Connections.StoredKind.Trigger => "Triggers",
        Core.Connections.StoredKind.Sequence => "Sequences",
        Core.Connections.StoredKind.Event => "Events",
        _ => "Functions",
    };
    public override string Name(Core.Connections.StoredFactKind kind) => kind switch
    {
        Core.Connections.StoredFactKind.Moment => "When",
        Core.Connections.StoredFactKind.State => "State",
        Core.Connections.StoredFactKind.Scheduler => "Scheduler of the server",
        Core.Connections.StoredFactKind.Schedule => "Schedule",
        Core.Connections.StoredFactKind.Starts => "Starts",
        Core.Connections.StoredFactKind.Ends => "Ends",
        Core.Connections.StoredFactKind.LastRun => "Last run",
        Core.Connections.StoredFactKind.Completion => "At the end",
        Core.Connections.StoredFactKind.TimeZone => "Time zone",
        Core.Connections.StoredFactKind.Arguments => "Arguments",
        Core.Connections.StoredFactKind.Returns => "Returns",
        Core.Connections.StoredFactKind.Language => "Language",
        Core.Connections.StoredFactKind.Behavior => "Behavior",
        Core.Connections.StoredFactKind.DataAccess => "Access to data",
        Core.Connections.StoredFactKind.Security => "Runs with the permissions of",
        Core.Connections.StoredFactKind.DataType => "Data type",
        Core.Connections.StoredFactKind.Start => "First number",
        Core.Connections.StoredFactKind.Increment => "Step",
        Core.Connections.StoredFactKind.Minimum => "Minimum",
        Core.Connections.StoredFactKind.Maximum => "Maximum",
        Core.Connections.StoredFactKind.Cache => "Numbers kept in memory",
        Core.Connections.StoredFactKind.Cycle => "Starts again at the end",
        Core.Connections.StoredFactKind.LastValue => "Last number given",
        Core.Connections.StoredFactKind.NextValue => "Next number to keep",
        Core.Connections.StoredFactKind.Column => "Column",
        Core.Connections.StoredFactKind.Owner => "Owner",
        Core.Connections.StoredFactKind.Created => "Created",
        Core.Connections.StoredFactKind.Changed => "Changed",
        _ => "Comment",
    };
    public override string NothingThatIsSeen => "Nothing that this account can see";
    public override string DefinitionHidden => "No permission to see the definition";
    public override string DefinitionHiddenText => "It exists, and the server does not show its text to this account. Its owner or an administrator of the server can give that permission.";
    public override string StoredMissing(string name) => $"{name} is not there";
    public override string StoredMissingText => "It was deleted or changed its name, or this account cannot see it any more.";
    public override string NoPermissionToSee => "No permission to see it";
    public override string NoneYet => "None yet";
    public override string CallsFunction => "Calls the function";
    public override string WriteAName => "Write a part of the name of a table, a column, an index, a function, a trigger or any other object.";
    public override string Searching => "Searching…";
    public override string FoundCount(int count, bool hasMore) => hasMore ? $"The first {Number(count)} results. There are more." : count == 1 ? "1 result" : $"{Number(count)} results";
    public override string ShowMore => "Show more results";
    public override string NoObjectFound(string connection, bool hasAccounts) =>
        hasAccounts ? $"Nothing with that name in {connection}. The search has only what this account can see, without the schemas of the system." : $"Nothing with that name in {connection}.";
    public override string Objects => "Objects";
    public override string QueriesGroup => "Queries";
    public override string ActionsGroup => "Actions";
    public override string IsOpen => "Open";
    public override string SavedOne => "Saved";
    public override string TableWord => "Table";
    public override string ViewWord => "View";
    public override string SearchSql => "Search in the SQL…";
    public override string AllConnections => "All the connections";
    public override string AllStates => "All the states";
    public override string StateDone => "Completed";
    public override string StateFailed => "Error";
    public override string StateCanceled => "Stopped";
    public override string StateUnknown => "Not known";
    public override string Hour => "Time";
    public override string Query => "Query";
    public override string State => "State";
    public override string Lasted => "Duration";
    public override string RowsWord => "Rows";
    public override string SavedCount(int count) => $"Saved · {count}";
    public override string HistoryTitle => "Query history";
    public override string OnlyHere => "Only in this computer";
    public override string HistoryNote(int days) => $"The history keeps the SQL, not the results: the last 5,000 queries, for {days} days.";
    public override string NoHistoryKept => "The history is turned off.";
    public override string ChangeInPrivacy => "Change it in Privacy";
    public override string QueryCount(int count) => count == 1 ? "1 query" : $"{Number(count)} queries";
    public override string FirstRowTime => "First row";
    public override string Total => "Total";
    public override string Open => "Open";
    public override string Appearance => "Appearance";
    public override string EditorAndQueries => "Editor and queries";
    public override string ShortcutsTitle => "Keyboard shortcuts";
    public override string Privacy => "Privacy";
    public override string UpdatesTitle => "Updates";
    public override string ThemeTitle => "Theme";
    public override string ThemeLight => "Light";
    public override string ThemeDark => "Dark";
    public override string ThemeSystem => "Like the system";
    public override string Interface => "Interface";
    public override string Language => "Language";
    public override string LanguageText => "It changes the next time that KinSQL starts. The messages of the server keep their own language.";
    public override string LanguageSystem => "Like the system";
    public override string InterfaceSize => "Size of the interface";
    public override string InterfaceSizeText => "Menus, tree and tables. The editor has its own size.";
    public override string TableDensity => "Height of the rows";
    public override string DensityCompact => "Compact";
    public override string DensityNormal => "Normal";
    public override string DensityWide => "Wide";
    public override string ReduceMotion => "Reduce motion";
    public override string DataTitle => "Data";
    public override string NumberFormatTitle => "Format of the numbers";
    public override string NumberFormatText => "Only how they look. What is copied, edited or exported is the value of the server.";
    public override string AsServer => "As the server gives them";
    public override string ShowNullAs => "Show NULL as";
    public override string EditorTitle => "Editor";
    public override string FontTitle => "Font";
    public override string SizeAndIndent => "Size and indentation";
    public override string TextSize => "Size of the text";
    public override string Indentation => "Indentation";
    public override string Spaces(int count) => $"{count} spaces";
    public override string KeywordsWhenFormatting => "Keywords when formatting";
    public override string UpperCase => "UPPER CASE";
    public override string LowerCase => "lower case";
    public override string AsWritten => "As written";
    public override string SuggestWhileWriting => "Suggest while writing";
    public override string SuggestWhileWritingText => "With the tables and columns of the connection. Ctrl Space always shows them.";
    public override string RunningTitle => "Running";
    public override string TimeLimit => "Longest time of a query";
    public override string TimeLimitText => "When it ends, the server is told to stop.";
    public override string NoLimit => "Without a limit";
    public override string LimitReached(TimeSpan limit) => $"The query was stopped because it reached the limit of {Duration(limit)} of the preferences.";
    public override string WarnOfWhole => "Ask before an UPDATE or DELETE without WHERE";
    public override string WarnOfWholeText => "In a production connection, everything that writes is always asked.";
    public override string SaveEach => "Save each statement";
    public override string SaveEachText => "If it is off, what is written waits in a transaction until COMMIT or ROLLBACK.";
    public override string SearchAction => "An action or a key…";
    public override string Reset => "Reset";
    public override string PressKeys => "Press the keys…";
    public override string ChangeShortcut(string action) => $"Change the keys of {action}";
    public override string NeedsControl => "It needs Ctrl or Alt";
    public override string UsedBy(string action) => $"Used by {action}";
    public override string PrivacyText => "The connections go from this computer to the server. KinSQL sends no reports and no statistics.";
    public override string LookForUpdates => "Look for updates";
    public override string LookForUpdatesText => "Once a day, in GitHub. It is the only thing that KinSQL would look for by itself.";
    public override string InThisComputer => "In this computer";
    public override string Passwords => "Passwords";
    public override string PasswordsText => "In the secure store of the system, never in a file of KinSQL.";
    public override string StoreAvailable => "Store available";
    public override string StoreMissing => "There is no store";
    public override string HistoryText => "The SQL that ran, that can have personal data.";
    public override string DoNotKeep => "Not kept";
    public override string Days(int count) => $"{count} days";
    public override string KeepTabs => "Recover the open tabs";
    public override string KeepTabsText => "Their text is saved in this computer, also if it never ran. Nothing runs when they are opened again.";
    public override string LocalData => "Local data";
    public override string OpenFolder => "Open folder";
    public override string DeleteEverything => "Delete everything…";
    public override string DeleteEverythingTitle => "Delete the local data";
    public override string DeleteEverythingText => "The connections, their passwords, the history, the saved queries and the snippets will be deleted from this computer. The queries that are open in tabs stay. Nothing is changed in the servers. It cannot be undone.";
    public override string DeleteEverythingAction => "Delete everything";
    public override string NeverChecked => "Never";
    public override string Channel => "Channel";
    public override string ChannelStable => "Versions that are ready for daily use.";
    public override string ChannelPreview => "What comes next, before it is finished.";
    public override string DownloadInBackground => "Download in the background";
    public override string DownloadInBackgroundText => "Only if it looks for updates by itself. It is installed when KinSQL is closed from here.";
    public override string LastCheck => "Last check";
    public override string LookNow => "Look now";
    public override string UpdateShort(string version) => $"KinSQL {version} available";
    public override string SeeInGitHub => "See it in GitHub";
    public override string ReportProblem => "Report a problem";
    public override string InstalledWord => "Installed";
    public override string VersionWord => "Version";
    public override string SystemWord => "System";
    public override string Diagnosis => "Diagnosis";
    public override string DiagnosisText => "Versions of KinSQL and of the system. Nothing of the connections.";

    protected override string[] Months { get; } = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
    public override string Name(Shell.ActionGroup group) => group switch { Shell.ActionGroup.Queries => "Queries", Shell.ActionGroup.Navigation => "Navigation", _ => "Tables" };

    public override string ReviewCount(int count) => count == 1 ? "Review 1 change" : $"Review {Number(count)} changes";
    public override string QueryDone(TimeSpan elapsed) => $"Query completed · {Duration(elapsed)}";

    public override string Development => "Local";
    public override string Yesterday => "Yesterday";
    public override string Now => "Now";
    public override string All => "All";
    public override string General => "General";
    public override string File => "File";
    public override string No => "No";
    public override string Optional => "Optional";
    public override string Duplicate => "Duplicate";
    public override string EditShort => "Edit";
    public override string CopyOf(string name) => $"{name} (copy)";
    public override string NothingFound => "Nothing found";
    public override string SeeConnections => "See all the connections";
    public override string SavedHere => "Saved in this computer";
    public override string SavedConnections(int count) => count == 1 ? "1 saved connection" : $"{Number(count)} saved connections";
    public override string SearchConnections => "Search by name, server or database…";
    public override string LastUsed => "Last used";
    public override string NotConnected => "not connected";
    public override string InStore => "Saved";
    public override string AskedEachTime => "Asked each time";
    public override string Protection => "Protection";
    public override string ProtectionText => "With read-only, the server refuses changes. It helps against oversights, and does not replace the permissions of the user.";
    public override string ProductionConfirms => "In production each change is always confirmed.";
    public override string ConfirmsWrites => "Confirm changes";
    public override string DeleteConnectionLabel => "Delete connection…";
    public override string NewConnectionText => "Connects KinSQL to a database.";
    public override string TestConnection => "Test connection";
    public override string OnlySave => "Only save";
    public override string SaveAndConnect => "Save and connect";
    public override string ItConnects => "Connection successful";
    public override string DatabaseFileHelp => "SQLite. The file has to exist.";
    public override string ShowPassword => "Show what is written";
    public override string SavedSecret => "Saved, not shown";
    public override string OnlyIfItHasOne => "Only if the key has one";
    public override string EncryptionLabel => "SSL mode";
    public override string EncryptionVerified => "Verify certificate and name (verify-full)";
    public override string EncryptionAuthority => "Verify certificate (verify-ca)";
    public override string EncryptionRequired => "Encrypt without verifying (require)";
    public override string EncryptionPreferred => "Encrypt if possible (prefer)";
    public override string EncryptionVerifiedHelp => "Encrypts the connection and checks that the certificate belongs to this server.";
    public override string EncryptionAuthorityHelp => "Encrypts and checks who issued the certificate, but not the name of the server.";
    public override string EncryptionRequiredHelp => "Encrypts, but does not check who answers. Somebody in the network could pretend to be the server.";
    public override string EncryptionPreferredHelp => "If the server does not encrypt, everything travels in clear, also the data. Only for a server in this computer.";
    public override string EncryptionModes => "What each mode checks";
    public override string EncryptionModesText => "require encrypts, but does not verify the server. verify-ca validates the authority. verify-full also validates the name.";
    public override string AuthorityFile => "Certificate of the authority (CA)";
    public override string AuthorityOfSystem => "The ones that the system trusts";
    public override string CertificateFile => "Client certificate";
    public override string CertificateKeyFile => "Private key";
    public override string UseSsh => "Connect through an SSH tunnel";
    public override string UseSshText => "The server of the database is looked for from the SSH machine.";
    public override string UseJump => "Go first through another SSH server";
    public override string SshHost => "SSH server";
    public override string SshUser => "SSH user";
    public override string SshKey => "Private key";
    public override string SshKeyFile => "Key file";
    public override string Passphrase => "Passphrase of the key";
    public override string FirstTimeOf(string server) => $"First connection with {server}";
    public override string CompareFingerprint => "Compare it with the fingerprint given by whoever manages the server.";
    public override string DidNotConnect => "The connection did not open";
    public override string LoginRefused(string user) => $"The server refused the password of {user}";
    public override string LoginRefusedAdvice => "The server answers. Check the user and the password, or from which computers the server admits that user.";
    public override string NoDatabase(string name) => $"There is no database {name}";
    public override string NoDatabaseAdvice => "The server answers and accepts the user. Check the name of the database.";
    public override string DatabaseDenied(string user) => $"{user} cannot use this database";
    public override string DatabaseDeniedAdvice => "The server accepts the user. Whoever manages it has to give permission.";
    public override string CertificateRefused => "The certificate of the server could not be verified";
    public override string CertificateRefusedAdvice => "Choose the certificate of its authority. Without it, it is not known who answers.";
    public override string NoEncryption => "The server does not offer encryption";
    public override string NoEncryptionAdvice => "If the server is in this computer, \"Encrypt if possible\" connects. Through a network, activate SSL in the server or use an SSH tunnel.";
    public override string NoAnswer(string server) => $"No answer from {server}";
    public override string NoAnswerAdvice => "Check the server and the port, that it is running, and that no firewall is in the way.";
    public override string HostChangedTitle => "The key of the SSH server has changed";
    public override string HostChangedAdvice => "Somebody could be in the middle. If the server was reinstalled, forget its key in the menu of the connection.";
    public override string TunnelRefused => "The SSH server refused the access";
    public override string TunnelRefusedAdvice => "The server answers. Check the user, and the key or the password.";
    public override string TunnelFailed => "The SSH tunnel did not open";
    public override string ImportConnections => "Import…";
    public override string ImportedText(int count, int skipped) => $"{SavedConnectionsFound(count)}{(skipped > 0 ? $" Another {Number(skipped)} are of databases that KinSQL does not use yet." : "")}";
    public override string SavedConnectionsFound(int count) => count == 1 ? "1 connection in the file." : $"{Number(count)} connections in the file.";
    public override string ImportedNote => "Passwords are not read. The ones without a known environment stay as Production, which confirms each change.";
    public override string NotAConnectionFile => "The file does not have connections that are understood. These can be read: data-sources.json of DBeaver, the servers exported by pgAdmin, connections.xml of MySQL Workbench and pg_service.conf.";

    public override string ImportConnectionsLong => "Import connections…";

    public override string Comma => "Comma ( , )";
    public override string Semicolon => "Semicolon ( ; )";
    public override string ExportResults => "Export results";
    public override string NameAndColumns(string name, int columns) => $"{name} · {(columns == 1 ? "1 column" : $"{Number(columns)} columns")}";
    public override string WithMark => "UTF-8 with BOM, for Excel";
    public override string Decimals => "Decimals";
    public override string PointDecimals => "Point: 128.50";
    public override string CommaDecimals => "Comma: 128,50";
    public override string NullValues => "NULL values";
    public override string EmptyCell => "Empty cell";
    public override string WithColumnNames => "Include the names of the columns";
    public override string ExcelHelp => "Numbers and dates are written as such. What Excel would round, like a number with more than 15 digits, is written as text.";
    public override string TargetTable => "Table of the INSERT statements";
    public override string TargetTableHelp => "It is only a name in the file. Nothing is written in the database.";
    public override string Preview => "Preview";
    public override string Copied => "Copied";
    public override string LoadedRows => "Loaded rows";
    public override string LoadedRowsText(long rows) => rows == 1 ? "1 row, as it is seen" : $"{Number(rows)} rows, as they are seen";
    public override string LoadedPart(long rows) => $"{Number(rows)} rows. The result is not complete.";
    public override string RunAgain => "Run again";
    public override string RunAgainText => "With the data of now, straight to the file";
    public override string CannotRunAgain => "The statement changes data, so it is not repeated";
    public override string ExportWithoutEdits => "The changes that are not saved are not exported.";
    public override string ExportRows(long rows) => rows == 1 ? "Export 1 row…" : $"Export {Number(rows)} rows…";
    public override string ExportAll => "Export…";
    public override string ImportCsvInto(string table) => $"Import CSV into {table}";
    public override string YearFirst => "YYYY-MM-DD";
    public override string DayFirst => "DD/MM/YYYY";
    public override string MonthFirst => "MM/DD/YYYY";
    public override string Dates => "Dates";
    public override string Columns => "Columns";
    public override string Review => "Review";
    public override string Result => "Result";
    public override string Example => "Example";
    public override string ColumnOfTheFile => "Column of the CSV";
    public override string ColumnOf(string table) => $"Column of {table}";
    public override string DoNotImport => "Do not import";
    public override string IsLeftOut => "Left out";
    public override string StepBack => "Back";
    public override string Checking => "checking…";
    public override string CheckingRows(long rows) => $"checking, {Number(rows)} rows…";
    public override string Rows(long rows) => rows == 1 ? "1 row" : $"{Number(rows)} rows";
    public override string RightRows(long rows) => rows == 1 ? "1 correct" : $"{Number(rows)} correct";
    public override string WrongRows(long rows) => rows == 1 ? "1 row is not valid" : $"{Number(rows)} rows are not valid";
    public override string ReviewRows(long rows) => rows == 1 ? "Review 1 row" : $"Review {Number(rows)} rows";
    public override string ImportRows(long rows) => rows == 1 ? "Import 1 row" : $"Import {Number(rows)} rows";
    public override string GivenByTheDatabase => "Given by the database";
    public override string UsesDefault(string value) => $"Uses {value}";
    public override string NeedsAValue => "Required, and without a value";
    public override string StaysNull => "Stays as NULL";
    public override string FileNotUnderstood => "The file could not be read";
    public override string AreLeftOut => "They are left out, in another file.";
    public override string LeftOutInAFile => "The rows that are left out are written, with the reason, in a .rejected.csv file next to the original one.";
    public override string RowsOfOtherLength(long rows, int columns) => $"{Rows(rows)} without {Number(columns)} values";
    public override string LinesAndExample(System.Collections.Generic.IReadOnlyList<long> lines, string example) => $"{(lines.Count == 1 ? "Line" : "Lines")} {string.Join(", ", lines.Select(Number))}{(example.Length > 0 ? $", for example {example}" : "")}.";
    public override string RowsWithProblem(long rows, string column, KinSQL.Core.Transfer.CsvProblem problem) => $"{Rows(rows)}, column {column}: {Problem(problem)}";
    public override string Problem(KinSQL.Core.Transfer.CsvProblem problem) => problem switch { KinSQL.Core.Transfer.CsvProblem.NotANumber => "it is not a number", KinSQL.Core.Transfer.CsvProblem.NotAnInteger => "it has decimals and the column does not admit them", KinSQL.Core.Transfer.CsvProblem.NotADate => "the date does not exist or is written in another way", KinSQL.Core.Transfer.CsvProblem.TooLong => "it is longer than what the column admits", KinSQL.Core.Transfer.CsvProblem.Missing => "the column needs a value", KinSQL.Core.Transfer.CsvProblem.OutOfRange => "it is out of the limits of the column", KinSQL.Core.Transfer.CsvProblem.NotInEncoding => "it has letters that the encoding of the column does not have", KinSQL.Core.Transfer.CsvProblem.NotAChoice => "it is not one of the values that the column admits", _ => "the row has another number of values" };
    public override string DatesNotSure => "The dates can be read in two ways";
    public override string DatesNotSureText => "None of the first rows says if the day or the month goes first. Check the order that is chosen above.";
    public override string RowsToInsert => "Rows to insert";
    public override string RowsLeftOut => "Left out";
    public override string Destination => "Destination";
    public override string HowItIsWritten => "How it is written";
    public override string IsProduction => "It is a production database";
    public override string IsProductionImport(string connection) => $"The rows are inserted in {connection}.";
    public override string IfSomethingFails => "If the server does not admit a row";
    public override string ToInsert => "insert";
    public override string ToClose => "close";
    public override KinSQL.Core.Transfer.DateOrder UsualDates => KinSQL.Core.Transfer.DateOrder.MonthFirst;

    // Transfers
    public override string CheckTransfer => "Check a transfer…";
    public override string TransferTitle => "Check a transfer";
    public override string TransferOnlyChecks => "It only checks. This version writes no rows.";
    public override string TransferEnds => "Source and destination";
    public override string TransferCheckStep => "Check";
    public override string TransferSource => "Source";
    public override string TransferAccount => "Account";
    public override string TransferChooseTable => "Choose the table of the destination.";
    public override string TransferOpenOnes => "The open connections of the same engine are here. MySQL and MariaDB count as two.";
    public override string TransferReading => "Reading the destination…";
    public override string TransferNotPossible => "It cannot be the destination";
    public override string TransferReadOnly(string connection) => $"{connection} only reads. To choose it as the destination, allow changes in it first.";
    public override string TransferSameTable => "It is the same table as the source, even if the connection has another name.";
    public override string TransferReadsTarget => "The query also reads the destination";
    public override string TransferReadsTargetText => "What is inserted could change what the query reads.";
    public override string TransferToProduction(string connection) => $"The destination, {connection}, is a production database";
    public override string TransferToProductionText => "Make sure that it is the one you want. The reads of the check are also work for the server.";
    public override string TransferAccept(string loss) => $"Accept: {loss}";
    public override string TransferFits => "It fits";
    public override string TransferCannotConvert => "The types cannot be converted";
    public override string TransferMayFail(string reasons) => $"It can fail: {reasons}";
    public override string TransferColumnCannotConvert(string column) => $"The values cannot be converted to the type of {column}. Choose another column or leave it out.";
    public override string TransferLossNotAccepted(string column) => $"{column} can lose data. Accept it in its row or leave it out.";
    public override string TransferColumnIsClosed(string column) => $"{column} takes no values: the database gives them, or the account has no permission.";
    public override string TransferLeaveOut => "Leave out";
    public override string TransferAboutTarget => "What the destination has";
    public override string TransferUniqueKeys(string keys) => $"Unique keys: {keys}";
    public override string TransferForeignKeys(string keys) => $"Foreign keys: {keys}";
    public override string TransferRules(string rules) => $"Other constraints: {rules}";
    public override string TransferTriggers(string triggers) => $"Triggers that would run: {triggers}";
    public override string TransferNoTriggers => "Triggers: none that this account can see";
    public override string TransferCounterStays(string column) => $"The counter of {column} does not move with the numbers that are inserted, so the next one could be repeated.";
    public override string TransferRowPolicies => "The table has policies for each row, that can refuse some.";
    public override string TransferMost => "Rows that can be left out before stopping";
    public override string TransferMostIsWrong => "Write how many rows can be left out, from 0.";
    public override string TransferRunCheck => "Check without writing";
    public override string TransferRunAgain => "Check again";
    public override string TransferChecking(long rows, long keys) => keys > 0 ? $"{Number(rows)} rows read, {Number(keys)} keys looked for in the destination…" : $"{Number(rows)} rows read…";
    public override string TransferRowsRead => "Rows read";
    public override string TransferWrongValues => "With wrong values";
    public override string TransferRepeated => "With a repeated key";
    public override string TransferExisting => "Keys that already exist";
    public override string TransferPartial => "Partial check";
    public override string TransferPartialText(long rows, string reason) => $"Only {Number(rows)} rows of the source were read. {reason} Nothing is known of the others.";
    public override string TransferWasStopped => "It was stopped.";
    public override string TransferWouldFail(long rows) => rows == 1 ? "At least 1 row would fail" : $"At least {Number(rows)} rows would fail";
    public override string TransferNothingFound => "No problem was found in what was checked";
    public override string TransferAllRead(long rows) => $"All the rows of the source were read: {Number(rows)}.";
    public override string TransferUndoesAll(long row) => row > 0 ? $"With all or nothing, it would stop at row {Number(row)} or before, and undo everything: no row would stay." : "With all or nothing, it would stop at the first row that failed and undo everything: no row would stay.";
    public override string TransferGoesOverMost(long most) => $"They are more than the {Number(most)} that can be left out: it would stop, and the rows saved until then would stay.";
    public override string TransferLeavesOut(long most) => $"The rows that failed would be left out and the others saved by parts. With more than {Number(most)}, it would stop, and what was saved would stay.";
    public override string TransferRowsAndExample(System.Collections.Generic.IReadOnlyList<long> rows, string example) => $"{(rows.Count == 1 ? "Row" : "Rows")} {string.Join(", ", rows.Select(Number))}{(example.Length > 0 ? $". For example: {example}" : "")}";
    public override string TransferChanged(string column, long values) => $"{column}: {(values == 1 ? "1 value would change" : $"{Number(values)} values would change")}, as it was accepted";
    public override string TransferExampleOnly(string example) => $"For example: {example}";
    public override string TransferRepeatedKey(string key, long rows) => $"{key}: {(rows == 1 ? "1 row repeats" : $"{Number(rows)} rows repeat")} the key of an earlier one of the source";
    public override string TransferExistingKey(string key, long rows) => $"{key}: {(rows == 1 ? "1 key already exists" : $"{Number(rows)} keys already exist")} in the destination";
    public override string TransferUnknown => "What is not known without writing";
    public override string TransferUnknownText => "Whether the foreign keys and the other constraints are met, what the triggers would do, whether the server admits each row, and what others change in the meantime.";
    public override string TransferKeyNotWhole(string key) => $"{key}: no keys were looked for, because the source does not give all its columns.";
    public override string TransferKeyNotCompared(string key) => $"{key}: it was not looked for whether its keys already exist in the destination.";
    public override string TransferKeyNotFound(string key, string error) => $"{key}: it could not be looked for in the destination. {error}";
    public override string TransferKeysCompared(string key, long keys) => $"{key}: only the first {Number(keys)} keys were looked for in the destination.";
    public override string TransferKeyIsLoose(string key) => $"{key}: the destination can take as equal texts that only differ in capitals, accents or spaces. Among the rows of the source, only the identical ones are counted.";
    public override string TransferKeyChanges(string key) => $"{key}: it loses data when it is converted, so two different keys could end up the same.";
    public override string TransferColumnsNotChecked(string columns) => $"Columns with values that KinSQL cannot check: {columns}.";
    public override string TransferOnlyReads => "The query changes data, so it cannot be the source.";
    public override string TransferSkipsWrong => "Leave out the rows that fail, up to a limit, and save the others";
    public override string TransferRepeatedNotLooked(string key) => $"{key}: repeated keys were not looked for among the rows of the source.";
    public override string TransferExistingFail => "A row whose key already exists in the destination fails. None is updated.";
    public override string TransferIndexNotChecked(string index) => $"{index}: KinSQL does not check this unique index.";
    public override string TransferReason(FitReason reason) => reason switch
    {
        FitReason.Nulls => "there can be NULL",
        FitReason.Range => "numbers or dates out of range",
        FitReason.Length => "texts that are too long",
        FitReason.Encoding => "letters that the encoding does not have",
        FitReason.Choice => "values that are not in the list",
        FitReason.Format => "values of another type or in another format",
        FitReason.ZeroDates => "dates with zeros",
        FitReason.Unknown => "only the server knows",
        FitReason.Decimals => "the decimals are rounded",
        FitReason.Precision => "the last digits are lost",
        FitReason.Time => "the time is lost",
        FitReason.Fraction => "fractions of a second are lost",
        FitReason.Zone => "the time zone changes",
        FitReason.Padding => "spaces or zeros at the end are not kept",
        FitReason.Writing => "it is written in another way, like 007 and 7",
        _ => "the server converts it in its own way",
    };
    public override string TransferProblem(TargetProblem problem) => problem switch
    {
        TargetProblem.View => "It is a view, and the rows go to a table.",
        TargetProblem.NotATable => "It is not a plain table: its rows are in another place or are not kept.",
        TargetProblem.ReadOnlyServer => "The server, or its file, does not admit changes.",
        TargetProblem.ReadOnlyAccount => "In this database, the sessions of the account only read.",
        _ => "The account has no permission to insert in this table.",
    };

    public override string ContinueEditing => "Keep editing";
    public override string OpenInEditor => "Open in the editor";
    public override string ApplyChanges(int count) => count == 1 ? "Apply 1 change" : $"Apply {Number(count)} changes";
    public override string AppliedTogether => "They are applied together: if one fails, none is saved.";
    public override string AppliedOneByOne => "The server saves each one at once: if one fails, the ones before it stay.";
    public override string AppliedInTransaction => "They stay in the open transaction until it is saved.";
    public override string OthersChanges => "Changes of other people";
    public override string OthersChangesText => "Before each change, the row is compared with the one that was read. If somebody changed it, everything is undone.";
    public override string IsProductionTitle(string name) => $"{name} is a production database";
    public override string IsProductionText => "The changes are seen at once by whoever uses it.";
    public override string Automatic => "automatic";
    public override string EditsSummary(int added, int changed, int deleted) => string.Join(" · ", new[] { added > 0 ? $"{Number(added)} new" : "", changed > 0 ? $"{Number(changed)} edited" : "", deleted > 0 ? $"{Number(deleted)} deleted" : "" }.Where(part => part.Length > 0));

    public override string ApplyingChanges => "Applying the changes…";
    public override string ChangesApplied(TimeSpan elapsed) => $"Changes saved · {Duration(elapsed)}";
    public override string ChangeFailed(string error, int number, int saved, int all) => $"{(saved == 0 ? "Nothing was saved." : $"{Number(saved)} of {Number(all)} statements were saved. Statement {Number(number)} failed.")} {error}";
    public override string NotConnectedYet => "The connection is not open.";
    public override string WrongFilter => "The value of a filter is not valid for its column.";
    public override string DiscardStructureQuestion(string name) => $"The changes to {name} are not saved and will be lost.";

    public override string Row => "Row";
    public override string ImportShort => "Import…";
    public override string AddFilter => "Add filter";
    public override string ApplyFilter => "Filter";
    public override string RemoveFilter(string text) => $"Remove the filter {text}";
    public override string PreviousRows => "Rows before these";
    public override string NextRows => "Rows after these";
    public override string SortBy(string column) => $"Sort by {column}";
    public override string EmptyTable => "The table has no rows";
    public override string EmptyTableText => "Rows can be added here, or imported from a CSV.";
    public override string Loading => "Loading…";
    public override string Value => "Value";
    public override string Condition => "Condition";
    public override string ColumnLabel => "Column";
    public override string TableRange(long first, long last, long? all, bool isGuess) => $"{Number(first)}-{Number(last)}{(all is { } count ? $" of {Number(count)}{(isGuess ? " est." : "")}" : "")}";
    public override string Name(Core.Editing.FilterKind kind) => kind switch { Core.Editing.FilterKind.Equal => "is equal to", Core.Editing.FilterKind.NotEqual => "is not equal to", Core.Editing.FilterKind.Greater => "is greater than", Core.Editing.FilterKind.GreaterOrEqual => "is at least", Core.Editing.FilterKind.Less => "is less than", Core.Editing.FilterKind.LessOrEqual => "is at most", Core.Editing.FilterKind.Contains => "contains", Core.Editing.FilterKind.StartsWith => "starts with", Core.Editing.FilterKind.OneOf => "is one of", Core.Editing.FilterKind.IsNull => "is NULL", _ => "is not NULL" };

    public override string Yes => "Yes";
    public override string TryAgain => "Try again";
    public override string NameLabel => "Name";
    public override string Type => "Type";
    public override string Comment => "Comment";
    public override string Default => "Default";
    public override string DefaultLabel => "Default value";
    public override string Nullable => "Null";
    public override string Method => "Method";
    public override string Definition => "Definition";
    public override string Indexes => "Indexes";
    public override string Constraints => "Keys and constraints";
    public override string SizeLabel => "Size";
    public override string Reads => "Reads";
    public override string Key => "Key";
    public override string PartsOf(string name) => $"Parts of {name}";
    public override string CouldNotRead(string name) => $"{name} could not be read";
    public override string AddColumn => "Add column";
    public override string NewColumn => "New column";
    public override string RemoveColumn => "Remove column";
    public override string ColumnTitle(string name) => $"Column {name}";
    public override string ColumnCount(int count) => count == 1 ? "1 column" : $"{Number(count)} columns";
    public override string AllowsNull => "Allows NULL";
    public override string CommentOfTable => "Comment of the table";
    public override string NothingPending => "No pending changes";
    public override string KeepColumn => "Keep column";
    public override string DropColumn => "Drop column";
    public override string UsedByTitle => "Used by";
    public override string UsualTypes => "Usual types";
    public override string OnlyRenames(string engine) => $"{engine} can only rename or drop a column that exists. For anything else the table has to be made again.";
    public override string OnlyWhenCreated(string engine) => $"{engine} only accepts constraints when the table is created.";
    public override string NewIndex => "New index";
    public override string CreateIndexAction => "Create index";
    public override string DropIndex => "Drop index…";
    public override string DropIndexAction => "Drop index";
    public override string DropIndexTitle(string name) => $"Drop the index {name}";
    public override string NewConstraint => "New constraint";
    public override string CreateConstraintAction => "Create constraint";
    public override string DropConstraint => "Drop constraint…";
    public override string DropConstraintAction => "Drop constraint";
    public override string DropConstraintTitle(string name) => $"Drop the constraint {name}";
    public override string IndexCount(int count) => count == 1 ? "1 index" : $"{Number(count)} indexes";
    public override string ConstraintCount(int count) => count == 1 ? "1 validated constraint" : $"{Number(count)} validated constraints";
    public override string ConstraintsNotValid(int all, int wrong) => $"{Number(all)} constraints · {Number(wrong)} not validated";
    public override string NotValidated => "Not validated";
    public override string NoIndexes => "The table has no indexes";
    public override string NoConstraints => "The table has no keys or constraints";
    public override string NoReads => "No reads";
    public override string InvalidIndex => "Not valid";
    public override string ReadsNote(string since) => $"Reads counted by the server{(since.Length > 0 ? $" since {since}" : "")}. Before dropping an index without reads, check it in the replicas too.";
    public override string MoreAbout(string name) => $"More about {name}";
    public override string Descending => "Descending";
    public override string ReferencedColumn => "Referenced column";
    public override string ReferencedTable => "References";
    public override string OnUpdate => "On update";
    public override string OnDelete => "On delete";
    public override string UniqueIndex => "Do not allow repeated values";
    public override string WithoutLocking => "Build it without stopping writes";
    public override string WithoutLockingHelp => "CONCURRENTLY. It takes longer. If it fails, it leaves an index that is not valid and has to be dropped.";
    public override string AlsoIndex => "Create an index too";
    public override string ForeignNotIndexed(string engine) => $"{engine} does not index foreign keys";
    public override string ForeignNotIndexedText => "Without the index, deleting a row of the other table has to read this one whole.";
    public override string ConditionHelp => "SQL that every row has to meet.";
    public override string DropTable => "Drop table…";
    public override string DropView => "Drop view…";
    public override string DropTableAction => "Drop table";
    public override string DropViewAction => "Drop view";
    public override string DropTableTitle(string name) => $"Drop the table {name}";
    public override string DropViewTitle(string name) => $"Drop the view {name}";
    public override string DropViewText => "Only the query is lost. The rows are in its tables.";
    public override string DropTableText(long? rows, int indexes) => rows is { } count ? $"The table, its {Number(count)} estimated rows and its indexes ({Number(indexes)}) are deleted. It cannot be undone." : $"The table, all its rows and its indexes ({Number(indexes)}) are deleted. It cannot be undone.";
    public override string DropTableAndViews(int count) => count == 1 ? "Drop table and view" : $"Drop table and {Number(count)} views";
    public override string ViewsDepend(int count, bool isView) => $"{(count == 1 ? "A view depends" : $"{Number(count)} views depend")} on this {(isView ? "view" : "table")}";
    public override string TablesReference(int count) => count == 1 ? "A table has a foreign key to this one" : $"{Number(count)} tables have foreign keys to this one";
    public override string StopIfUsed => "Stop if something depends on it";
    public override string StopIfUsedText(string engine) => $"RESTRICT. {engine} will refuse to drop it.";
    public override string DropDependents(int count) => count == 1 ? "Drop the view too" : $"Drop the {Number(count)} views too";
    public override string DropDependentsText(string names, bool andKeys) => $"CASCADE. Drops {names}{(andKeys ? ", and the foreign keys to this table" : "")}, and whatever depends on them.";
    public override string DropReferences => "Drop the foreign keys too";
    public override string DropReferencesText => "CASCADE. The other tables and their rows stay, without that check.";
    public override string ViewsWillFail => "The views stay, but they do not work until the table exists again.";
    public override string WriteToConfirm(string name) => $"Write {name} to confirm";
    public override string OnlyToRead => "Read-only. From the catalog of the database.";
    public override string LineCount(int count) => count == 1 ? "1 line" : $"{Number(count)} lines";
    public override string SaveView => "Save view";
    public override string SaveViewTitle(string name) => $"Save the view {name}";
    public override string ViewLoaded => "View loaded";
    public override string ViewKeepsColumns => "Saving keeps the columns";
    public override string ViewKeepsColumnsText => "CREATE OR REPLACE can only add columns at the end. To remove them or to change their type, the view has to be made again.";
    public override string ViewIsMadeAgain => "Saving makes it again";
    public override string ViewIsMadeAgainText => "SQLite cannot replace a view. It is dropped and created together: if something fails, it stays as it was.";
    public override string MaterializedTitle => "It keeps its own rows";
    public override string MaterializedText => "A materialized view cannot be replaced. It has to be dropped and created again.";
    public override string OnlyOneView => "The text has to be only one CREATE VIEW statement.";
    public override string DependsOn => "Depends on";
    public override string FirstRows(long count) => $"First {Number(count)} rows";
    public override string Permissions => "Permissions";
    public override string Who => "Who";
    public override string Where => "Where";
    public override string CanGrant => "Can grant them";
    public override string NoGrants => "No permissions to show";
    public override string NoGrantsText => "Only its owner can use it, or this user cannot see the permissions of others.";
    public override string NewTable => "New table";
    public override string NewTableLabel => "New table…";
    public override string CreateTable => "Create table";
    public override string CreateTableTitle(string name) => $"Create the table {name}";
    public override string SqlToRun => "SQL that will run";
    public override string NewTableMissing => "The SQL appears when the table and its columns have a name and a type.";
    public override string NoKey => "No key";
    public override string MakeAutomatic => "Give the next number";
    public override string NotAutomatic => "Do not give the next number";
    public override string MoveUp => "Move up";
    public override string MoveDown => "Move down";
    public override string ForeignKeyOf(string name) => $"Foreign key of {name}";
    public override string MakeIndexOn(string name) => $"Create an index on {name}";
    public override string ViewStructure => "View structure";
    public override string ViewDefinition => "View definition";
    public override string Name(KinSQL.Desktop.Tables.TablePart part, bool isView) => part switch { KinSQL.Desktop.Tables.TablePart.Data => "Data", KinSQL.Desktop.Tables.TablePart.Structure => "Structure", KinSQL.Desktop.Tables.TablePart.Indexes => "Indexes and keys", KinSQL.Desktop.Tables.TablePart.Definition => isView ? "Definition" : "DDL", _ => "Permissions" };
    public override string Name(Core.Structure.ConstraintKind kind) => kind switch { Core.Structure.ConstraintKind.Primary => "Primary key", Core.Structure.ConstraintKind.Unique => "Unique", Core.Structure.ConstraintKind.Foreign => "Foreign key", Core.Structure.ConstraintKind.Check => "Check", _ => "Other" };
    public override string Name(Core.Structure.DefinitionKind kind) => kind switch { Core.Structure.DefinitionKind.Index => "Indexes", Core.Structure.DefinitionKind.Comment => "Comments", Core.Structure.DefinitionKind.Trigger => "Triggers", Core.Structure.DefinitionKind.Grant => "Permissions", _ => "Table" };
    public override string Name(Core.Structure.GrantScope scope) => scope switch { Core.Structure.GrantScope.Object => "Here", Core.Structure.GrantScope.Schema => "Whole schema", _ => "Whole server" };

    public override string Required => "required";

    public override string Pid => "PID";
    public override string ProcessesTitle => "Processes and sessions";
    public override string StatisticsTitle => "Database statistics";
    public override string SessionCount(int count) => count == 1 ? "1 session" : $"{Number(count)} sessions";
    public override string ActiveCount(int count) => $"{Number(count)} active";
    public override string SearchSessions => "Search PID, user or application…";
    public override string Application => "Application";
    public override string OwnSession => "this window";
    public override string ActiveState => "Active";
    public override string IdleState => "Idle";
    public override string IdleInTransactionState => "Idle in transaction";
    public override string WaitEvent => "Wait event";
    public override string WaitType => "Type of wait";
    public override string CurrentQuery => "Current query";
    public override string LastQuery => "Last query";
    public override string InThisState => "In this state";
    public override string SessionTitle(long id) => $"Session {id}";
    public override string QueryStarted => "Query started";
    public override string ClientAddress => "Client";
    public override string WaitsFor(string ids) => $"Waiting for PID {ids}";
    public override string Blocks(string ids) => $"PID {ids} waits for this session";
    public override string KeepsConnection => "Keeps the connection";
    public override string CancelQueryMore => "Cancel query…";
    public override string EndSessionMore => "End session…";
    public override string CancelQuery => "Cancel the query";
    public override string EndSession => "End the session";
    public override string CancelQueryText => "The application receives an error and keeps the connection.";
    public override string EndSessionText => "Closes the connection and undoes its open transaction.";
    public override string StopQueryOf(long id) => $"Stop the query of {id}";
    public override string EndSessionOf(long id) => $"End the session {id}";
    public override string RunningFor(string time) => $"running for {time}";
    public override string StillBlocked => "The block will go on";
    public override string StillBlockedText(long blocker, string state, string time, long id) => $"It is held by PID {blocker}, {state} for {time}. Cancelling {id} does not release it.";
    public override string SeeSession(long id) => $"See {id}";
    public override string SessionGone(long id) => $"Session {id} was already doing something else, or it had ended. Nothing was stopped.";
    public override string QueryStopped(long id) => $"The server was asked to cancel the query of {id}";
    public override string SessionEnded(long id) => $"The server was asked to end the session {id}";
    public override string OnlyOwnSessions => "Only the sessions that this user can see";
    public override string NoSessionSelected => "Choose a session to see what it does.";
    public override string NoSqlSeen => "The server does not say what it runs. It can need more permissions.";
    public override string LessThanASecond => "< 1 s";
    public override string ChooseConnectionText => "This tool shows a database. Choose a connection first.";
    public override string Asking => "Asking the server…";
    public override string CouldNotRefresh => "Could not be updated";
    public override string TotalSize => "Total size";
    public override string SizeParts => "Data, indexes and others";
    public override string SizeOfFile => "The database file";
    public override string SizeOfSchema => "Data and indexes";
    public override string Sessions => "Sessions";
    public override string ActiveNow(int count) => $"{Number(count)} active at this moment";
    public override string CacheHits => "Cache hits";
    public override string CacheHitsText => "Blocks since the last restart";
    public override string FreeSpace => "Free space";
    public override string FreeSpaceText => "VACUUM gives it back to the disk";
    public override string SchemaOf(string name) => $"Schema {name}";
    public override string StorageByType => "Storage by type";
    public override string StorageOf(string name) => $"How the total size of {name} is shared";
    public override string DataPart => "Data";
    public override string OtherPart => "Others";
    public override string UsedPart => "In use";
    public override string FreePart => "Free";
    public override string SizesByTable => "Size of each table";
    public override string RowsByTable => "Tables";
    public override string OrderedBySize => "Ordered by total size";
    public override string EstimatedRows => "Estimated rows";
    public override string TotalWord => "Total";
    public override string SizesNote => "Sizes are shown rounded. Rows are estimates of the catalog.";
    public override string SqliteSizesNote => "SQLite does not say how much each table takes. Rows are known only after ANALYZE.";
    public override string TableTotal(int count) => count == 1 ? "1 table" : $"{Number(count)} tables";
    public override string CopySql => "Copy SQL";

    public override string NoConnectionHere => "There is no connection";

    public override string BackWord => "Back";

    public override string Analyze => "Analyze";
    public override string AnalyzeQuery => "Analyze the query";
    public override string PlanTitle => "Execution plan";
    public override string RealFigures => "Real figures";
    public override string OnlyEstimates => "Estimates";
    public override string CopyPlan => "Copy plan";
    public override string BackToResults => "Back to the results";
    public override string PlanChoice => "How to analyze";
    public override string PlanningTime => "Planning";
    public override string ExecutionTime => "Execution";
    public override string RealRows => "Real rows";
    public override string EstimatedCost => "Estimated cost";
    public override string Milliseconds(double value) => $"{Decimal(value, 3)} ms";
    public override string Operation => "Operation";
    public override string TimeMs => "Time (ms)";
    public override string LoopsWord => "Loops";
    public override string CostWord => "Cost";
    public override string PlanTimesNote => "Times and rows are the ones of each loop. The time of a step includes the ones of the steps inside it.";
    public override string PlanEstimatesNote => "These are estimates. The query did not run.";
    public override string Relation => "Table";
    public override string IndexWord => "Index";
    public override string ReturnedRows => "Returned rows";
    public override string DiscardedRows => "Discarded rows";
    public override string MatchApplied => "Condition of the search";
    public override string FilterApplied => "Applied filter";
    public override string Analyzing => "Analyzing the query…";
    public override string PlanMeasured => "Analysis completed · The query ran to measure times and rows.";
    public override string PlanEstimated => "Analysis completed · The query did not run.";
    public override string PlanNotMeasured => "Analysis completed · The query changes data, so it did not run and there are only estimates.";
    public override string PlanFailed => "The query could not be analyzed";
    public override string PlanInTransaction => "There is an open transaction. Save it or undo it before the analysis.";
    public override string NoPlanYet => "No query has been analyzed";
    public override string NoPlanYetText(string keys) => $"Analyze ({keys}) shows how the server finds the rows of the statement where the cursor is.";
    public override string AnalyzeOne => "Select only one statement to analyze it.";
    public override string ExpandStep => "Show or hide what is inside";

    public override string Name(Core.Admin.PlanKind kind) => kind switch { Core.Admin.PlanKind.Limit => "Limit of rows", Core.Admin.PlanKind.Join => "Join", Core.Admin.PlanKind.Sort => "Order", Core.Admin.PlanKind.Group => "Grouping", Core.Admin.PlanKind.Filter => "Filter", Core.Admin.PlanKind.Scan => "Whole table", Core.Admin.PlanKind.IndexScan => "Index", _ => "" };

    public override string DiagramCrumb => "Diagram of the schema";
    public override string SearchTables => "Search tables…";
    public override string ZoomIn => "Bigger";
    public override string ZoomOut => "Smaller";
    public override string ZoomReset => "Real size";
    public override string FitAll => "Fit";
    public override string Inspector => "Inspector";
    public override string SelectedRelation => "Selected relation";
    public override string SelectedTable => "Selected table";
    public override string NothingSelected => "Nothing is selected";
    public override string PrimaryKeyWord => "Primary key";
    public override string ForeignKeyWord => "Foreign key";
    public override string DependentTable => "Dependent table";
    public override string Cardinality => "Cardinality";
    public override string OneToMany => "One to many";
    public override string OneToOne => "One to one";
    public override string RelationsOfSchema => "Relations of the schema";
    public override string RelationTotal(int count) => count == 1 ? "1 relation" : $"{Number(count)} relations";
    public override string MoreColumns(int count) => count == 1 ? "1 more column" : $"{Number(count)} more columns";
    public override string ColumnsWord => "Columns";
    public override string ReferencesOut => "References";
    public override string ReferencesIn => "Referenced by";
    public override string OpenTableAction => "Open table";
    public override string NoTablesHere => "The schema has no tables";
    public override string NoRelations => "No foreign keys join these tables.";
    public override string DiagramHelp => "Diagram: arrows move it, + and − change its size, Enter opens the selected table";

    public override string ReferencedTableLong => "Referenced table";

    public override string SearchRoles => "Search roles…";
    public override string NewRole => "New role";
    public override string NewAccount => "New account";
    public override string RoleKindSuper => "Superuser";
    public override string RoleKindLogin => "Logs in";
    public override string RoleKindGroup => "Group";
    public override string RoleSystem => "Of the server";
    public override string ChangePassword => "Change password…";
    public override string ChangePasswordAction => "Change password";
    public override string ChangePasswordOf(string name) => $"Change the password of {name}";
    public override string ChangePasswordText => "The sessions that are open go on. The next ones need the new password.";
    public override string MemberOfWord => "Member of";
    public override string NoGroup => "None";
    public override string SessionsWord => "Connections";
    public override string SessionsOf(int now, int? most) => most is { } limit ? $"{Number(now)} of {Number(limit)}" : $"{Number(now)}, no limit";
    public override string ExpiresWord => "Expires";
    public override string NeverWord => "Never";
    public override string ExpiredWord => "Expired";
    public override string CreateDatabasesWord => "Create databases";
    public override string PermissionsIn(string schema) => $"Permissions in {schema}";
    public override string PermissionsInText => "Inherited permissions are changed in the group that gives them.";
    public override string OriginWord => "Origin";
    public override string MixedOrigin => "Mixed";
    public override string DirectOrigin => "Direct";
    public override string OwnerOrigin => "Owner";
    public override string EveryoneOrigin => "Everyone";
    public override string SchemaOrigin => "Whole database";
    public override string ServerOrigin => "Whole server";
    public override string NewMark => "New";
    public override string RemovedMark => "Removed";
    public override string UnsavedChanges(int count) => count == 1 ? "1 unsaved change" : $"{Number(count)} unsaved changes";
    public override string ApplyAccess(int count) => count == 1 ? "Apply change" : "Apply changes";
    public override string NoAccessChanges => "Press a cell to give or remove a permission";
    public override string NoAccessReadOnly => "The connection is read-only: permissions can be seen, and not changed";
    public override string AccessAllowed(string privilege, string table) => $"{privilege} on {table}: allowed";
    public override string AccessDenied(string privilege, string table) => $"{privilege} on {table}: not allowed";
    public override string AccessFrom(string origin) => $"It comes from: {origin}. It is not changed from here.";
    public override string AccessAlso(string origin) => $"Without it, this would still allow it: {origin}";
    public override string CannotEnter(string role, string schema) => $"{role} cannot use the schema {schema}";
    public override string CannotEnterText => "Without the USAGE permission, those of its tables have no effect. It is added when one is given.";
    public override string OnlyOwnRole => "This user is not allowed to see the other accounts";
    public override string AccessNotChanged(int count) => count == 1 ? "1 permission is still as it was: another user gave it, and only that user or a superuser can remove it." : $"{Number(count)} permissions are still as they were: another user gave them, and only that user or a superuser can remove them.";
    public override string ChooseRole => "Choose a role to see what it can do";
    public override string RoleType => "Type";
    public override string FromHost => "Comes in from";
    public override string FromHostHelp => "An address, or % for any.";
    public override string NewPassword => "New password";
    public override string RepeatPassword => "Repeat the password";
    public override string PasswordsDiffer => "The passwords are not the same";
    public override string PasswordLetters => "The password can only have letters without accents, numbers and signs of the keyboard: others are not read the same by all the clients.";
    public override string PasswordInClear => "This connection is not encrypted";
    public override string PasswordInClearText => "The new password would travel to the server as it is, and someone in the network could read it.";
    public override string RoleExists(string name) => $"There is already one that is called {name}";
    public override string CreateRoleAction => "Create role";
    public override string CreateAccountAction => "Create account";
    public override string RolesCount(int count) => count == 1 ? "1 role" : $"{Number(count)} roles";
    public override string UnsavedAccess(int count) => count == 1 ? "1 change of permissions" : $"{Number(count)} changes of permissions";

    public override string NewCopy => "New copy";
    public override string CopyContent => "Content";
    public override string CopyAll => "Everything";
    public override string CopyStructure => "Structure";
    public override string CopyData => "Data";
    public override string CopyFormat => "Format";
    public override string CopyTables => "Tables";
    public override string FormatDump => "Custom (.dump)";
    public override string FormatDumpHelp => "Compressed. It is restored in one step: all or nothing.";
    public override string FormatSqlHelp => "Text that any client can run.";
    public override string FormatFile => "Database (.db)";
    public override string FormatFileHelp => "The same database in another file, also while others use it.";
    public override string WithRoutines => "Also routines and events";
    public override string AllTablesOf(int count) => $"All · {TableTotal(count)}";
    public override string SomeTables(int count, int all) => $"{count} of {all} tables";
    public override string ChooseAllTables => "All the tables";
    public override string SaveIn => "Save in";
    public override string ChooseWord => "Choose…";
    public override string EqualCommand => "Equivalent command";
    public override string UsesProgram(string program) => $"It uses {program}, found in this computer.";
    public override string UsesNoProgram => "SQLite makes the copy: no program is needed.";
    public override string LooksForProgram => "Looking for the program that makes the copy…";
    public override string NoProgram(string names) => $"{names} is not in this computer";
    public override string NoProgramText(string server) => $"The copy is made with the program of the engine. It comes with the client tools of {server}. If it is in another folder, choose it. The version has to be the one of the server or a later one.";
    public override string ChooseProgramFolder => "Choose folder…";
    public override string CreateCopy => "Create copy";
    public override string CopyingNow(string size) => $"Copying… {size}";
    public override string CopyDone(string file, string size, TimeSpan time) => $"{file} is complete · {size} · {Duration(time)}";
    public override string CopyFailed => "The copy was not made";
    public override string CopyCanceled => "The copy was stopped and its file was deleted";
    public override string CopyWarnings => "The program warned about something";
    public override string CopyExists(string file) => $"There is already a file {file}. The new copy takes its place when it is complete.";
    public override string ReplaceFile => "Replace file";
    public override string CopyNeedsPlace => "Choose where to save it: the folder has to exist.";
    public override string CopiesMade => "Copies made from this computer";
    public override string CopiesMadeText => "KinSQL keeps the list, not the files.";
    public override string NoCopies => "There are no copies of this connection yet";
    public override string FileWord => "File";
    public override string DateWord => "Date";
    public override string SizeWord => "Size";
    public override string CopyComplete => "Complete";
    public override string CopyMissing => "Not found";
    public override string CopyChanged => "Changed";
    public override string CopyChangedText => "The file does not have the size that it had when it was made";
    public override string RestoreWord => "Restore…";
    public override string LocateWord => "Locate…";
    public override string RestoreFromFile => "Restore from a file…";
    public override string RestoreTitle(string file) => $"Restore {file}";
    public override string RestoreInto(string database, string server) => $"In {database} · {server}";
    public override string RestoreAction => "Restore";
    public override string RestoreAdds => "Create what is missing";
    public override string RestoreAddsText => "If something of the copy already exists, it stops and nothing changes.";
    public override string RestoreReplaces => "Replace what there is";
    public override string RestoreReplacesText => "Deletes the tables that are in the copy and creates them again. What was written after the copy is lost.";
    public override string RestoreFileText => "The whole database is replaced by the one of the copy. What was written after it is lost.";
    public override string RestoreOwners => "Keep owners and permissions";
    public override string RestoreOwnersText => "The roles of the copy have to exist in this server.";
    public override string RestoringNow => "Restoring…";
    public override string RestoreDone(string file, TimeSpan time) => $"{file} was restored in {Duration(time)}";
    public override string RestoreFailed => "The copy was not restored: the database is as it was";
    public override string RestoreStopped => "The restore was stopped";
    public override string RestoreStoppedText => "The server undoes what was not finished. Look at the tables before going on.";
    public override string RestoreNeedsWriting => "The connection is read-only: allow changes to restore";
    public override string AuthorityNeeded => "The program cannot always use the authorities of the system. Choose the file of the authority in the connection.";
    public override string CopyFirst => "Make a copy first…";

    public override string CopyFormatSql => "SQL (.sql)";
    public override string CopySearchTables => "Search tables…";

    public override string RestoreNote(string file) => $"-- Restored from {file}";

    public override string OpenTabs => "Open tabs";

    public override string ConnectionAddress => "Address of the connection";

    public override string EditNeedsWriting => "This connection only reads. To edit the rows, changes have to be allowed.";

    public override string StopNeedsWriting => "This connection is read-only";
    public override string StopNeedsWritingText => "Stopping a query or a session changes the work of somebody else. To do it, allow changes in this connection.";
    public override string StopNotSent => "Nothing was stopped";
    public override string StopNotSentText => "The connection changed while the question was open, so the order was not sent.";
    public override string HiddenWritesInTransaction => "Here the server does not tell a SELECT that calls a function that changes data from one that only reads: it runs without asking.";
    public override string ReadsAskInTransaction => "Here the server cannot refuse what a query changes through a function, so each query asks before it runs.";

    public override string PartCanStay => "A part can stay saved";

    public override string IfAStatementFails => "If the server refuses a statement";
}
