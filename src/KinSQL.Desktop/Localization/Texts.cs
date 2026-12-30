using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;

namespace KinSQL.Desktop.Localization;

/// <summary>
/// Every text of the interface. A language is a class that implements all of
/// them, so a translation that is missing does not compile.
/// </summary>
public abstract class Texts
{
    public static Texts Current { get; } = SystemLanguage.IsSpanish() ? new SpanishTexts() : new EnglishTexts();

    /// <summary>For thousands and decimals in the interface. Values of the database are never changed.</summary>
    protected abstract (string Group, string Decimal) Separators { get; }

    public abstract string Engine { get; }
    public abstract string Host { get; }
    public abstract string Port { get; }
    public abstract string User { get; }
    public abstract string Password { get; }
    public abstract string Database { get; }
    public abstract string EncryptionVerified { get; }
    public abstract string EncryptionRequired { get; }
    public abstract string EncryptionPreferred { get; }
    public abstract string Connect { get; }
    public abstract string EncryptionLabel { get; }
    public abstract string HostNeeded { get; }
    public abstract string Disconnect { get; }
    public abstract string Run { get; }
    public abstract string Cancel { get; }

    public abstract string NotConnected { get; }
    public abstract string Connecting { get; }
    public abstract string Connected { get; }
    public abstract string InvalidPort { get; }
    public abstract string ReadOnly { get; }
    public abstract string Encrypted { get; }
    public abstract string NotEncrypted { get; }
    public abstract string ServerTooOld { get; }
    public abstract string ServerUnsafe { get; }
    public abstract string CannotConnect(string reason);

    public abstract string Running(long rows, TimeSpan elapsed);
    public abstract string Canceling(long rows, TimeSpan elapsed);
    public abstract string Rows(long rows, TimeSpan elapsed);
    public abstract string Outcome(QueryOutcome outcome, string rows, string error);
    public abstract string Refused(Refusal refusal);

    public abstract string Results { get; }
    public abstract string ResultsSize(long rows, int columns);
    public abstract string Cell(long row, string column, string value);

    public abstract string NothingHere { get; }
    public abstract string ChooseConnection { get; }
    public abstract string NewConnection { get; }
    public abstract string EditConnection { get; }
    public abstract string ConnectionName { get; }
    public abstract string Environment { get; }
    public abstract string Development { get; }
    public abstract string Staging { get; }
    public abstract string Production { get; }
    public abstract string DatabaseFile { get; }
    public abstract string Browse { get; }
    public abstract string Save { get; }
    public abstract string GoBack { get; }
    public abstract string Edit { get; }
    public abstract string Delete { get; }
    public abstract string Replace { get; }
    public abstract string NameNeeded { get; }
    public abstract string DatabaseNeeded { get; }
    public abstract string NewQuery { get; }
    public abstract string ViewRows { get; }
    public abstract string CopyName { get; }
    public abstract string Refresh { get; }
    public abstract string Filter { get; }
    public abstract string Explorer { get; }
    public abstract string Saved { get; }
    public abstract string History { get; }
    public abstract string Search { get; }
    public abstract string ClearHistory { get; }
    public abstract string ClearHistoryQuestion { get; }
    public abstract string RunAll { get; }
    public abstract string SaveQuery { get; }
    public abstract string OpenFile { get; }
    public abstract string CloseTab { get; }
    public abstract string RunningQuestion(string tab);
    public abstract string Stopped { get; }
    public abstract string DefaultSchema { get; }
    public abstract string NoConnection { get; }
    public abstract string NoTabs { get; }
    public abstract string FindText { get; }
    public abstract string NewerData { get; }
    public abstract string OtherWindow { get; }
    public abstract string CannotUseData(string reason);
    public abstract string CannotSave(string reason);
    public abstract string CannotOpenFile(string reason);
    public abstract string FileTooLarge { get; }
    public abstract string QueryTitle(int number);
    public abstract string DeleteConnection(string name);
    public abstract string DeleteQuery(string name);
    public abstract string ReplaceQuery(string name);
    public abstract string ConnectTo(string name);
    public abstract string NoMatches { get; }
    public abstract string SavePassword { get; }
    public abstract string NoStore { get; }
    public abstract string Trust { get; }
    public abstract string ForgetHosts { get; }
    public abstract string ForgetHostsQuestion { get; }
    public abstract string SshTunnel { get; }
    public abstract string UseSsh { get; }
    public abstract string UseJump { get; }
    public abstract string SshLoginLabel { get; }
    public abstract string SshKey { get; }
    public abstract string SshAgent { get; }
    public abstract string Certificates { get; }
    public abstract string AuthorityFile { get; }
    public abstract string CertificateFile { get; }
    public abstract string CertificateKeyFile { get; }
    public abstract string SshIncomplete { get; }
    public abstract string CertificateIncomplete { get; }
    public abstract string FileMissing(string file);
    public abstract string PasswordOf(string who);
    public abstract string PassphraseOf(string file);
    public abstract string TrustQuestion(HostKey key);
    public abstract string HostNotTrusted(HostKey key);
    public abstract string HostChanged(HostKey key);
    public abstract string Copy { get; }
    public abstract string EditCell { get; }
    public abstract string SetNull { get; }
    public abstract string AddRow { get; }
    public abstract string DeleteRow { get; }
    public abstract string KeepRow { get; }
    public abstract string DefaultValue { get; }
    public abstract string SaveChanges { get; }
    public abstract string DiscardEdits { get; }
    public abstract string GoOn { get; }
    public abstract string CloseAnyway { get; }
    public abstract string Writing { get; }
    public abstract string AllowWriting { get; }
    public abstract string StopWriting { get; }
    public abstract string Begin { get; }
    public abstract string BeginTip { get; }
    public abstract string Commit { get; }
    public abstract string Rollback { get; }
    public abstract string Understood { get; }
    public abstract string TransactionOpen { get; }
    public abstract string TransactionLost { get; }
    public abstract string TransactionStarted { get; }
    public abstract string TransactionSaved { get; }
    public abstract string TransactionUndone { get; }
    public abstract string NoTransaction { get; }
    public abstract string NotAllUndone { get; }
    public abstract string StateLost { get; }
    public abstract string SavingEdits { get; }
    public abstract string EditsCanceled { get; }
    public abstract string CommitUnknown(string error);
    public abstract string CommitFailed(bool isOpen, string error);
    public abstract string LostTransaction(TransactionState state, string error);
    public abstract string EditsFailed(string error);
    public abstract string EditsNotUndone(string error);
    public abstract string KeptInAnotherWay(IReadOnlyList<KeptValue> values);
    public abstract string RunAgainToEdit { get; }
    public abstract string EditsSaved(int count);
    public abstract string EditsInTransaction(int count);
    public abstract string PendingEdits(int count);
    public abstract string DiscardEditsQuestion(int count);
    public abstract string OpenTransactionQuestion(string tab);
    public abstract string AllowWritingQuestion(string name);
    public abstract string ConfirmEdits(int count, string name, bool isProduction);
    public abstract string ConfirmWrites(int count, string name, bool isProduction, bool isBroad);
    public abstract string HiddenWrite(string name);
    public abstract string Conflict(ConflictReason reason, long row, string detail);
    public abstract string NotEditable(NotEditableReason reason);
    /// <param name="rows">Null if it gave no result.</param>
    public abstract string WriteOutcome(QueryOutcome outcome, QueryRun run, long? rows, TransactionState transaction, string error);
    public abstract string Kind(SuggestionKind kind);

    // About
    public abstract string About { get; }
    public abstract string AboutText { get; }
    public abstract string Licenses { get; }
    public abstract string FindUpdate { get; }
    public abstract string UpdateNote { get; }
    public abstract string NotInstalled(string address);
    public abstract string UpdateFailed(string error);
    public abstract string FindingUpdate { get; }
    public abstract string IsLastVersion { get; }
    public abstract string UpdateFound(string version);
    public abstract string DownloadUpdate { get; }
    public abstract string DownloadingUpdate(int percent);
    public abstract string UpdateReady { get; }
    public abstract string RestartNow { get; }

    // Files
    public abstract string ExportResult { get; }
    public abstract string Export { get; }
    public abstract string ExportTip { get; }
    public abstract string ExportTable { get; }
    public abstract string ImportCsv { get; }
    public abstract string Import { get; }
    public abstract string RunFile { get; }
    public abstract string ChooseFile { get; }
    public abstract string Format { get; }
    public abstract string Separator { get; }
    public abstract string Comma { get; }
    public abstract string Semicolon { get; }
    public abstract string TabCharacter { get; }
    public abstract string WithHeader { get; }
    public abstract string ForExcel { get; }
    public abstract string TargetTable { get; }
    public abstract string TableNeeded { get; }
    public abstract string Encoding { get; }
    public abstract string FirstRowHasNames { get; }
    public abstract string EmptyIsNull { get; }
    public abstract string WhereItGoes { get; }
    public abstract string LeftOut { get; }
    public abstract string NoColumns { get; }
    public abstract string FileIsEmpty { get; }
    public abstract string NotUtf8 { get; }
    public abstract string ColumnNumber(int number);
    public abstract string ColumnTwice(string name);
    public abstract string ColumnIsGenerated(string name);
    public abstract string AllOrNothing { get; }
    public abstract string StopAtError { get; }
    public abstract string LeaveWrongRows { get; }
    public abstract string ScriptCannotUndo { get; }
    public abstract string TableCannotUndo { get; }
    public abstract string StoppingFile { get; }
    public abstract string ReadingFile(long percent);
    public abstract string Exporting(long rows, long bytes, TimeSpan elapsed);
    public abstract string Exported(long rows, long bytes, TimeSpan elapsed, string path);
    public abstract string ExportCanceled { get; }
    public abstract string ExportFailed(string error);
    public abstract string ImportQuestion(string file, string table, string connection, bool isProduction);
    public abstract string ImportNote(string file, string table);
    public abstract string RunFileNote(string file);
    public abstract string RunFileQuestion(string file, string connection, string schema, bool isProduction, ScriptSummary summary);
    public abstract string Importing(bool isRows, long done, long rejected, long percent, TimeSpan elapsed);
    /// <param name="rejectedPath">Where the rows that were not accepted are, if there are any.</param>
    public abstract string Imported(bool isRows, ImportResult result, long rejected, string rejectedPath, TimeSpan elapsed, string error);

    protected string Size(long bytes) => bytes < 1024 * 1024 ? $"{Number((bytes + 1023) / 1024)} KB"
        : bytes < 1024L * 1024 * 1024 ? $"{Number(bytes / (1024 * 1024))} MB" : $"{(bytes / (1024.0 * 1024 * 1024)).ToString("0.0", new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = Separators.Decimal })} GB";

    protected string Number(long value) =>
        value.ToString("#,0", new System.Globalization.NumberFormatInfo { NumberGroupSeparator = Separators.Group });

    protected string Seconds(TimeSpan value) =>
        value.TotalSeconds.ToString("0.0", new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = Separators.Decimal }) + " s";

    public string Name(DatabaseEnvironment environment) => environment switch
    {
        DatabaseEnvironment.Production => Production,
        DatabaseEnvironment.Staging => Staging,
        _ => Development,
    };
}
