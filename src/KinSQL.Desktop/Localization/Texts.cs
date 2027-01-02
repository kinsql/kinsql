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
    public abstract string Connect { get; }
    public abstract string HostNeeded { get; }
    public abstract string Disconnect { get; }
    public abstract string Run { get; }
    public abstract string Cancel { get; }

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
    public abstract string SshLoginLabel { get; }
    public abstract string SshAgent { get; }
    public abstract string Certificates { get; }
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
    /// <param name="address">Where the server is.</param>
    public abstract string ConfirmReads(int count, string name, string address, bool isProduction);
    /// <summary>The edits were saved, and the rows that are seen are the ones from before.</summary>
    public abstract string NotReadAgain { get; }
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
    public abstract string TabCharacter { get; }
    public abstract string TableNeeded { get; }
    public abstract string Encoding { get; }
    public abstract string FirstRowHasNames { get; }
    public abstract string EmptyIsNull { get; }
    public abstract string WhereItGoes { get; }
    public abstract string NoColumns { get; }
    public abstract string FileIsEmpty { get; }
    public abstract string FileHasParameters(string name, long line);

    public abstract string ParametersTitle { get; }
    public abstract string Snippets { get; }
    public abstract string SnippetCount(int count);
    public abstract string InsertSnippet { get; }
    public abstract string NewSnippet { get; }
    public abstract string EditSnippet { get; }
    public abstract string SaveAsSnippet { get; }
    public abstract string SnippetName { get; }
    public abstract string SnippetEngine { get; }
    public abstract string AllEngines { get; }
    public abstract string SnippetHelp { get; }
    public abstract string SnippetNeedsText { get; }
    public abstract string SnippetTooLong(int most);
    public abstract string SnippetExists(string name);
    public abstract string SnippetHasSecret { get; }
    public abstract string DeleteSnippet(string name);
    public abstract string NoSnippets { get; }
    public abstract string NoSnippetsText { get; }
    public abstract string ParametersSubtitle(int count, string connection, bool isProduction);
    public abstract string ParametersHelp { get; }
    public abstract string ParameterName { get; }
    public abstract string ParameterValue { get; }
    public abstract string ParameterType { get; }
    public abstract string Name(Core.Sql.ParameterType type);
    /// <summary>How a value of this type is written.</summary>
    public abstract string HowToWrite(Core.Sql.ParameterType type);
    public abstract string WrongValue(string name, Core.Sql.ParameterType type);
    public abstract string TooManyDigits(string name);
    public abstract string Confidential { get; }
    public abstract string ConfidentialTip { get; }
    public abstract string ConfidentialValue { get; }
    public abstract string NullTip { get; }
    public abstract string EmptyValue { get; }
    public abstract string Characters(int count);
    public abstract string ParameterPlace { get; }
    public abstract string ParameterNeedsType { get; }
    public abstract string UseParameters { get; }
    public abstract string UseParametersText { get; }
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
    public abstract string ImportNote(string file, string table);
    public abstract string RunFileNote(string file);
    public abstract string RunFileQuestion(string file, string connection, string schema, bool isProduction, ScriptSummary summary);
    public abstract string Importing(bool isRows, long done, long rejected, long percent, TimeSpan elapsed);
    /// <param name="rejectedPath">Where the rows that were not accepted are, if there are any.</param>
    public abstract string Imported(bool isRows, ImportResult result, long rejected, string rejectedPath, TimeSpan elapsed, string error);

    public abstract string Close { get; }
    public abstract string Connections { get; }
    public abstract string Tools { get; }
    public abstract string Tables { get; }
    public abstract string Views { get; }
    public abstract string Preferences { get; }
    public abstract string SearchObjects { get; }
    public abstract string NoConnections { get; }
    public abstract string NoConnectionsText { get; }
    public abstract string Minimize { get; }
    public abstract string Maximize { get; }
    public abstract string RestoreSize { get; }
    public abstract string ShowSide { get; }
    public abstract string Offline { get; }
    public abstract string NoConnectionsShort { get; }
    public abstract string Position(int line, int column);
    public abstract string WelcomeTitle { get; }
    public abstract string WelcomeText { get; }
    public abstract string ReadyTitle { get; }
    public abstract string ReadyText { get; }
    public abstract string PasteAddress { get; }
    public abstract string PasteAddressText { get; }
    public abstract string AddressNotValid { get; }
    public abstract string AddressExample { get; }
    public abstract string Continue { get; }
    public abstract string SearchOrRun { get; }
    public abstract string FindObject { get; }
    public abstract string GoToLastTab { get; }
    public abstract string GoForward { get; }
    public abstract string FollowKey { get; }
    public abstract string SeeReferring { get; }
    public abstract string KeysOfRow { get; }
    public abstract string ReferringTitle { get; }
    public abstract string FindKey { get; }
    public abstract string NoKeys { get; }
    public abstract string NothingRefers { get; }
    public abstract string ReferringNote { get; }
    public abstract string SelectARow { get; }
    public abstract string KeyNotSaved { get; }
    public abstract string FollowTo(string table);
    public abstract string FollowToOne(string tables);
    public abstract string BackTo(string title);
    public abstract string KeyHasNull(string column, bool isReferred);
    public abstract string KeyNotExact(string column);
    public abstract string KeyNotShown(string column);
    public abstract string KeyNoTarget(string table);
    public abstract string SearchEverything { get; }
    public abstract string OpenSqlFile { get; }
    public abstract string AllShortcuts { get; }

    public abstract string Page(Shell.PageKind kind);
    public abstract string Name(Shell.ActionGroup group);

    public abstract string ShiftKey { get; }
    public abstract string SpaceKey { get; }
    public abstract string RunQuery { get; }
    public abstract string RunSelectionOrAll { get; }
    public abstract string Stop { get; }
    public abstract string FormatSql { get; }
    public abstract string FormatText { get; }
    public abstract string NewQueryTab { get; }
    public abstract string NextTab { get; }
    public abstract string PreviousTab { get; }
    public abstract string ReviewChanges { get; }
    public abstract string Connection { get; }
    public abstract string Schema { get; }
    public abstract string TransactionOpenText { get; }
    public abstract string StopTrying { get; }
    public abstract string ReconnectNow { get; }
    public abstract string Previous { get; }
    public abstract string Next { get; }
    public abstract string ResizeResults { get; }
    public abstract string FilterResults { get; }

    // The whole value of a cell
    public abstract string ShowValue { get; }
    public abstract string SeeWholeValue { get; }
    public abstract string ResizeValue { get; }
    public abstract string CloseValue { get; }
    public abstract string ValueOrRecord { get; }
    public abstract string RecordWord { get; }
    public abstract string NoCell { get; }
    public abstract string NoCellText { get; }
    public abstract string ValueNotRead { get; }
    public abstract string PlainText { get; }
    public abstract string LongText { get; }
    public abstract string OnlySpaces { get; }
    public abstract string EmptyText { get; }
    public abstract string EmptyTextHelp { get; }
    public abstract string Binary { get; }
    public abstract string EmptyBinary { get; }
    public abstract string EmptyBinaryHelp { get; }
    public abstract string NullHelp { get; }
    public abstract string NoValueYet { get; }
    public abstract string NotSavedYet { get; }
    public abstract string NotSavedHelp { get; }
    public abstract string NotJson { get; }
    public abstract string JsonShape { get; }
    public abstract string Indented { get; }
    public abstract string AsReceived { get; }
    public abstract string CopyExact { get; }
    public abstract string CopyAsSeen { get; }
    public abstract string SaveValue { get; }
    public abstract string CopiedWithNul { get; }
    public abstract string NotCopied { get; }
    public abstract string TooLongToCopy { get; }
    public abstract string Saving { get; }
    public abstract string PartWord { get; }
    public abstract string PreviousPart { get; }
    public abstract string NextPart { get; }
    public abstract string RowNumber(long row);
    public abstract string Characters(long count);
    public abstract string ByteCount(long count);
    public abstract string NotJsonText(long line, long at);
    public abstract string PartsCount(int count);
    public abstract string PartRange(long first, long last, long all);
    public abstract string ValueSaved(string file);

    public abstract string CopyError { get; }
    public abstract string Messages { get; }
    public abstract string InProgress { get; }
    public abstract string OneError { get; }
    public abstract string RowCount(long rows);
    public abstract string CanEditRows { get; }
    public abstract string StatementDone { get; }
    public abstract string NothingYet { get; }
    public abstract string NothingYetText(string run, string all);
    public abstract string StillWorking { get; }
    public abstract string StillWorkingText { get; }
    public abstract string ServerSession(int id);
    public abstract string NoRowsTitle { get; }
    public abstract string NoRowsText { get; }
    public abstract string CanceledTitle { get; }
    public abstract string FailedTitle { get; }
    public abstract string MissingColumn(string name);
    public abstract string MissingTable(string name);
    public abstract string WrongSyntax { get; }
    public abstract string ErrorPlace(int line, int column);
    public abstract string SimilarColumn(string table, string name);
    public abstract string SimilarTable(string name);
    public abstract string ChangeTo(string name);
    public abstract string GoToLine(int line);
    public abstract string ServerAnswer { get; }
    public abstract string ErrorCode { get; }
    public abstract string Range(long first, long last, long all);
    public abstract string FilteredRange(long first, long last, long all, bool isCut);
    public abstract string TooLongToFormat { get; }
    public abstract string LostConnection(string address);
    public abstract string TextIsSaved { get; }
    public abstract string NothingWasOpen { get; }
    public abstract string RowsOf(DateTimeOffset when);
    public abstract string NextTry(int seconds, int number, int all);
    public abstract string Reconnecting { get; }
    public abstract string NoMoreTries { get; }
    public abstract string RowsInCatalog { get; }
    public abstract string Around(long rows);
    public abstract string NotKnown { get; }
    public abstract string NoWhere(string word);
    public abstract string ChangesAll(string table);
    public abstract string DeletesAll(string table);
    public abstract string WholeTableInTransaction { get; }
    public abstract string WholeTableAtOnce { get; }
    public abstract string RunInTransaction { get; }
    public abstract string RunWithoutTransaction { get; }
    public abstract string PalettePlaceholder { get; }
    public abstract string PaletteMove { get; }
    public abstract string PaletteOther { get; }
    public abstract string PaletteActions { get; }
    public abstract string PaletteObjects { get; }
    public abstract string ObjectsOf(string connection);
    public abstract string FoundIn(string kind, string table, string schema);
    public abstract string Name(Core.Connections.FoundKind kind);
    public abstract string ShortName(Core.Connections.StoredKind kind);
    /// <summary>The name of a group with all the ones of a kind.</summary>
    public abstract string Names(Core.Connections.StoredKind kind);
    public abstract string Name(Core.Connections.StoredFactKind kind);
    public abstract string NothingThatIsSeen { get; }
    public abstract string DefinitionHidden { get; }
    public abstract string DefinitionHiddenText { get; }
    public abstract string StoredMissing(string name);
    public abstract string StoredMissingText { get; }
    public abstract string NoPermissionToSee { get; }
    public abstract string NoneYet { get; }
    public abstract string CallsFunction { get; }
    public abstract string WriteAName { get; }
    public abstract string Searching { get; }
    public abstract string FoundCount(int count, bool hasMore);
    public abstract string ShowMore { get; }
    public abstract string NoObjectFound(string connection, bool hasAccounts);
    public abstract string Objects { get; }
    public abstract string QueriesGroup { get; }
    public abstract string ActionsGroup { get; }
    public abstract string IsOpen { get; }
    public abstract string SavedOne { get; }
    public abstract string TableWord { get; }
    public abstract string ViewWord { get; }
    public abstract string SearchSql { get; }
    public abstract string AllConnections { get; }
    public abstract string AllStates { get; }
    public abstract string StateDone { get; }
    public abstract string StateFailed { get; }
    public abstract string StateCanceled { get; }
    public abstract string StateUnknown { get; }
    public abstract string Hour { get; }
    public abstract string Query { get; }
    public abstract string State { get; }
    public abstract string Lasted { get; }
    public abstract string RowsWord { get; }
    public abstract string SavedCount(int count);
    public abstract string HistoryTitle { get; }
    public abstract string OnlyHere { get; }
    public abstract string HistoryNote(int days);
    public abstract string NoHistoryKept { get; }
    public abstract string ChangeInPrivacy { get; }
    public abstract string QueryCount(int count);
    public abstract string FirstRowTime { get; }
    public abstract string Total { get; }
    public abstract string Open { get; }
    public abstract string Appearance { get; }
    public abstract string EditorAndQueries { get; }
    public abstract string ShortcutsTitle { get; }
    public abstract string Privacy { get; }
    public abstract string UpdatesTitle { get; }
    public abstract string ThemeTitle { get; }
    public abstract string ThemeLight { get; }
    public abstract string ThemeDark { get; }
    public abstract string ThemeSystem { get; }
    public abstract string Interface { get; }
    public abstract string Language { get; }
    public abstract string LanguageText { get; }
    public abstract string LanguageSystem { get; }
    public abstract string InterfaceSize { get; }
    public abstract string InterfaceSizeText { get; }
    public abstract string TableDensity { get; }
    public abstract string DensityCompact { get; }
    public abstract string DensityNormal { get; }
    public abstract string DensityWide { get; }
    public abstract string ReduceMotion { get; }
    public abstract string DataTitle { get; }
    public abstract string NumberFormatTitle { get; }
    public abstract string NumberFormatText { get; }
    public abstract string AsServer { get; }
    public abstract string ShowNullAs { get; }
    public abstract string EditorTitle { get; }
    public abstract string FontTitle { get; }
    public abstract string SizeAndIndent { get; }
    public abstract string TextSize { get; }
    public abstract string Indentation { get; }
    public abstract string Spaces(int count);
    public abstract string KeywordsWhenFormatting { get; }
    public abstract string UpperCase { get; }
    public abstract string LowerCase { get; }
    public abstract string AsWritten { get; }
    public abstract string SuggestWhileWriting { get; }
    public abstract string SuggestWhileWritingText { get; }
    public abstract string RunningTitle { get; }
    public abstract string TimeLimit { get; }
    public abstract string TimeLimitText { get; }
    public abstract string NoLimit { get; }
    public abstract string LimitReached(TimeSpan limit);
    public abstract string WarnOfWhole { get; }
    public abstract string WarnOfWholeText { get; }
    public abstract string SaveEach { get; }
    public abstract string SaveEachText { get; }
    public abstract string SearchAction { get; }
    public abstract string Reset { get; }
    public abstract string PressKeys { get; }
    public abstract string ChangeShortcut(string action);
    public abstract string NeedsControl { get; }
    public abstract string UsedBy(string action);
    public abstract string PrivacyText { get; }
    public abstract string LookForUpdates { get; }
    public abstract string LookForUpdatesText { get; }
    public abstract string InThisComputer { get; }
    public abstract string Passwords { get; }
    public abstract string PasswordsText { get; }
    public abstract string StoreAvailable { get; }
    public abstract string StoreMissing { get; }
    public abstract string HistoryText { get; }
    public abstract string DoNotKeep { get; }
    public abstract string Days(int count);
    public abstract string KeepTabs { get; }
    public abstract string KeepTabsText { get; }
    public abstract string LocalData { get; }
    public abstract string OpenFolder { get; }
    public abstract string DeleteEverything { get; }
    public abstract string DeleteEverythingTitle { get; }
    public abstract string DeleteEverythingText { get; }
    public abstract string DeleteEverythingAction { get; }
    public abstract string NeverChecked { get; }
    public abstract string Channel { get; }
    public abstract string ChannelStable { get; }
    public abstract string ChannelPreview { get; }
    public abstract string DownloadInBackground { get; }
    public abstract string DownloadInBackgroundText { get; }
    public abstract string LastCheck { get; }
    public abstract string LookNow { get; }
    public abstract string UpdateShort(string version);
    public abstract string SeeInGitHub { get; }
    public abstract string ReportProblem { get; }
    public abstract string InstalledWord { get; }
    public abstract string VersionWord { get; }
    public abstract string SystemWord { get; }
    public abstract string Diagnosis { get; }
    public abstract string DiagnosisText { get; }

    public abstract string ReviewCount(int count);
    public abstract string QueryDone(TimeSpan elapsed);

    public abstract string Development { get; }
    public abstract string Yesterday { get; }
    public abstract string Now { get; }
    public abstract string All { get; }
    public abstract string General { get; }
    public abstract string File { get; }
    public abstract string No { get; }
    public abstract string Optional { get; }
    public abstract string Duplicate { get; }
    public abstract string EditShort { get; }
    public abstract string CopyOf(string name);
    public abstract string NothingFound { get; }
    public abstract string SeeConnections { get; }
    public abstract string SavedHere { get; }
    public abstract string SavedConnections(int count);
    public abstract string SearchConnections { get; }
    public abstract string LastUsed { get; }
    public abstract string NotConnected { get; }
    public abstract string InStore { get; }
    public abstract string AskedEachTime { get; }
    public abstract string Protection { get; }
    public abstract string ProtectionText { get; }
    public abstract string ProductionConfirms { get; }
    public abstract string ConfirmsWrites { get; }
    public abstract string DeleteConnectionLabel { get; }
    public abstract string NewConnectionText { get; }
    public abstract string TestConnection { get; }
    public abstract string OnlySave { get; }
    public abstract string SaveAndConnect { get; }
    public abstract string ItConnects { get; }
    public abstract string DatabaseFileHelp { get; }
    public abstract string ShowPassword { get; }
    public abstract string SavedSecret { get; }
    public abstract string OnlyIfItHasOne { get; }
    public abstract string EncryptionLabel { get; }
    public abstract string EncryptionVerified { get; }
    public abstract string EncryptionAuthority { get; }
    public abstract string EncryptionRequired { get; }
    public abstract string EncryptionPreferred { get; }
    public abstract string EncryptionVerifiedHelp { get; }
    public abstract string EncryptionAuthorityHelp { get; }
    public abstract string EncryptionRequiredHelp { get; }
    public abstract string EncryptionPreferredHelp { get; }
    public abstract string EncryptionModes { get; }
    public abstract string EncryptionModesText { get; }
    public abstract string AuthorityFile { get; }
    public abstract string AuthorityOfSystem { get; }
    public abstract string CertificateFile { get; }
    public abstract string CertificateKeyFile { get; }
    public abstract string UseSsh { get; }
    public abstract string UseSshText { get; }
    public abstract string UseJump { get; }
    public abstract string SshHost { get; }
    public abstract string SshUser { get; }
    public abstract string SshKey { get; }
    public abstract string SshKeyFile { get; }
    public abstract string Passphrase { get; }
    public abstract string FirstTimeOf(string server);
    public abstract string CompareFingerprint { get; }
    public abstract string DidNotConnect { get; }
    public abstract string LoginRefused(string user);
    public abstract string LoginRefusedAdvice { get; }
    public abstract string NoDatabase(string name);
    public abstract string NoDatabaseAdvice { get; }
    public abstract string DatabaseDenied(string user);
    public abstract string DatabaseDeniedAdvice { get; }
    public abstract string CertificateRefused { get; }
    public abstract string CertificateRefusedAdvice { get; }
    public abstract string NoEncryption { get; }
    public abstract string NoEncryptionAdvice { get; }
    public abstract string NoAnswer(string server);
    public abstract string NoAnswerAdvice { get; }
    public abstract string HostChangedTitle { get; }
    public abstract string HostChangedAdvice { get; }
    public abstract string TunnelRefused { get; }
    public abstract string TunnelRefusedAdvice { get; }
    public abstract string TunnelFailed { get; }
    public abstract string ImportConnections { get; }
    public abstract string ImportedText(int count, int skipped);
    public abstract string SavedConnectionsFound(int count);
    public abstract string ImportedNote { get; }
    public abstract string NotAConnectionFile { get; }

    public abstract string ImportConnectionsLong { get; }

    public abstract string Comma { get; }
    public abstract string Semicolon { get; }
    public abstract string ExportResults { get; }
    public abstract string NameAndColumns(string name, int columns);
    public abstract string WithMark { get; }
    public abstract string Decimals { get; }
    public abstract string PointDecimals { get; }
    public abstract string CommaDecimals { get; }
    public abstract string NullValues { get; }
    public abstract string EmptyCell { get; }
    public abstract string WithColumnNames { get; }
    public abstract string ExcelHelp { get; }
    public abstract string TargetTable { get; }
    public abstract string TargetTableHelp { get; }
    public abstract string Preview { get; }
    public abstract string Copied { get; }
    public abstract string LoadedRows { get; }
    public abstract string LoadedRowsText(long rows);
    public abstract string LoadedPart(long rows);
    public abstract string RunAgain { get; }
    public abstract string RunAgainText { get; }
    public abstract string CannotRunAgain { get; }
    public abstract string ExportWithoutEdits { get; }
    public abstract string ExportRows(long rows);
    public abstract string ExportAll { get; }
    public abstract string ImportCsvInto(string table);
    public abstract string YearFirst { get; }
    public abstract string DayFirst { get; }
    public abstract string MonthFirst { get; }
    public abstract string Dates { get; }
    public abstract string Columns { get; }
    public abstract string Review { get; }
    public abstract string Result { get; }
    public abstract string Example { get; }
    public abstract string ColumnOfTheFile { get; }
    public abstract string ColumnOf(string table);
    public abstract string DoNotImport { get; }
    public abstract string IsLeftOut { get; }
    public abstract string StepBack { get; }
    public abstract string Checking { get; }
    public abstract string CheckingRows(long rows);
    public abstract string Rows(long rows);
    public abstract string RightRows(long rows);
    public abstract string WrongRows(long rows);
    public abstract string ReviewRows(long rows);
    public abstract string ImportRows(long rows);
    public abstract string GivenByTheDatabase { get; }
    public abstract string UsesDefault(string value);
    public abstract string NeedsAValue { get; }
    public abstract string StaysNull { get; }
    public abstract string FileNotUnderstood { get; }
    public abstract string AreLeftOut { get; }
    public abstract string LeftOutInAFile { get; }
    public abstract string RowsOfOtherLength(long rows, int columns);
    public abstract string LinesAndExample(System.Collections.Generic.IReadOnlyList<long> lines, string example);
    public abstract string RowsWithProblem(long rows, string column, KinSQL.Core.Transfer.CsvProblem problem);
    public abstract string Problem(KinSQL.Core.Transfer.CsvProblem problem);
    public abstract string DatesNotSure { get; }
    public abstract string DatesNotSureText { get; }
    public abstract string RowsToInsert { get; }
    public abstract string RowsLeftOut { get; }
    public abstract string Destination { get; }
    public abstract string HowItIsWritten { get; }
    public abstract string IsProduction { get; }
    public abstract string IsProductionImport(string connection);
    public abstract string IfSomethingFails { get; }
    public abstract string ToInsert { get; }
    public abstract string ToClose { get; }

    /// <summary>The order in which the dates are usually written, to use it when a file does not make it clear.</summary>
    public abstract KinSQL.Core.Transfer.DateOrder UsualDates { get; }

    // Transfers
    public abstract string CheckTransfer { get; }
    public abstract string TransferTitle { get; }
    public abstract string TransferOnlyChecks { get; }
    public abstract string TransferEnds { get; }
    public abstract string TransferCheckStep { get; }
    public abstract string TransferSource { get; }
    public abstract string TransferAccount { get; }
    public abstract string TransferChooseTable { get; }
    public abstract string TransferOpenOnes { get; }
    public abstract string TransferReading { get; }
    public abstract string TransferNotPossible { get; }
    public abstract string TransferReadOnly(string connection);
    public abstract string TransferSameTable { get; }
    public abstract string TransferReadsTarget { get; }
    public abstract string TransferReadsTargetText { get; }
    public abstract string TransferToProduction(string connection);
    public abstract string TransferToProductionText { get; }
    public abstract string TransferAccept(string loss);
    public abstract string TransferFits { get; }
    public abstract string TransferCannotConvert { get; }
    public abstract string TransferMayFail(string reasons);
    public abstract string TransferColumnCannotConvert(string column);
    public abstract string TransferLossNotAccepted(string column);
    public abstract string TransferColumnIsClosed(string column);
    public abstract string TransferLeaveOut { get; }
    public abstract string TransferAboutTarget { get; }
    public abstract string TransferUniqueKeys(string keys);
    public abstract string TransferForeignKeys(string keys);
    public abstract string TransferRules(string rules);
    public abstract string TransferTriggers(string triggers);
    public abstract string TransferNoTriggers { get; }
    public abstract string TransferCounterStays(string column);
    public abstract string TransferRowPolicies { get; }
    public abstract string TransferMost { get; }
    public abstract string TransferMostIsWrong { get; }
    public abstract string TransferRunCheck { get; }
    public abstract string TransferRunAgain { get; }
    public abstract string TransferChecking(long rows, long keys);
    public abstract string TransferRowsRead { get; }
    public abstract string TransferWrongValues { get; }
    public abstract string TransferRepeated { get; }
    public abstract string TransferExisting { get; }
    public abstract string TransferPartial { get; }
    public abstract string TransferPartialText(long rows, string reason);
    public abstract string TransferWasStopped { get; }
    public abstract string TransferWouldFail(long rows);
    public abstract string TransferNothingFound { get; }
    public abstract string TransferAllRead(long rows);
    public abstract string TransferUndoesAll(long row);
    public abstract string TransferGoesOverMost(long most);
    public abstract string TransferLeavesOut(long most);
    public abstract string TransferRowsAndExample(System.Collections.Generic.IReadOnlyList<long> rows, string example);
    public abstract string TransferChanged(string column, long values);
    public abstract string TransferExampleOnly(string example);
    public abstract string TransferRepeatedKey(string key, long rows);
    public abstract string TransferExistingKey(string key, long rows);
    public abstract string TransferUnknown { get; }
    public abstract string TransferUnknownText { get; }
    public abstract string TransferKeyNotWhole(string key);
    public abstract string TransferKeyNotCompared(string key);
    public abstract string TransferKeyNotFound(string key, string error);
    public abstract string TransferKeysCompared(string key, long keys);
    public abstract string TransferKeyIsLoose(string key);
    public abstract string TransferKeyChanges(string key);
    public abstract string TransferColumnsNotChecked(string columns);
    public abstract string TransferOnlyReads { get; }
    public abstract string TransferSkipsWrong { get; }
    public abstract string TransferRepeatedNotLooked(string key);
    public abstract string TransferExistingFail { get; }
    public abstract string TransferIndexNotChecked(string index);
    public abstract string TransferReason(FitReason reason);
    public abstract string TransferProblem(TargetProblem problem);
    public string SizeOf(long bytes) => Size(bytes);

    public abstract string ContinueEditing { get; }
    public abstract string OpenInEditor { get; }
    public abstract string ApplyChanges(int count);
    public abstract string AppliedTogether { get; }
    public abstract string AppliedOneByOne { get; }
    public abstract string AppliedInTransaction { get; }
    public abstract string OthersChanges { get; }
    public abstract string OthersChangesText { get; }
    public abstract string IsProductionTitle(string name);
    public abstract string IsProductionText { get; }
    public abstract string Automatic { get; }
    public abstract string EditsSummary(int added, int changed, int deleted);

    public abstract string ApplyingChanges { get; }
    public abstract string ChangesApplied(TimeSpan elapsed);
    public abstract string ChangeFailed(string error, int number, int saved, int all);
    public abstract string NotConnectedYet { get; }
    public abstract string WrongFilter { get; }
    public abstract string DiscardStructureQuestion(string name);

    public abstract string Row { get; }
    public abstract string ImportShort { get; }
    public abstract string AddFilter { get; }
    public abstract string ApplyFilter { get; }
    public abstract string RemoveFilter(string text);
    public abstract string PreviousRows { get; }
    public abstract string NextRows { get; }
    public abstract string SortBy(string column);
    public abstract string EmptyTable { get; }
    public abstract string EmptyTableText { get; }
    public abstract string Loading { get; }
    public abstract string Value { get; }
    public abstract string Condition { get; }
    public abstract string ColumnLabel { get; }
    public abstract string TableRange(long first, long last, long? all, bool isGuess);
    public abstract string Name(Core.Editing.FilterKind kind);

    /// <summary>For the markup of the explorer.</summary>
    public static string NewTableTip => Current.NewTable;

    public abstract string Yes { get; }
    public abstract string TryAgain { get; }
    public abstract string NameLabel { get; }
    public abstract string Type { get; }
    public abstract string Comment { get; }
    public abstract string Default { get; }
    public abstract string DefaultLabel { get; }
    public abstract string Nullable { get; }
    public abstract string Method { get; }
    public abstract string Definition { get; }
    public abstract string Indexes { get; }
    public abstract string Constraints { get; }
    public abstract string SizeLabel { get; }
    public abstract string Reads { get; }
    public abstract string Key { get; }
    public abstract string PartsOf(string name);
    public abstract string CouldNotRead(string name);
    public abstract string AddColumn { get; }
    public abstract string NewColumn { get; }
    public abstract string RemoveColumn { get; }
    public abstract string ColumnTitle(string name);
    public abstract string ColumnCount(int count);
    public abstract string AllowsNull { get; }
    public abstract string CommentOfTable { get; }
    public abstract string NothingPending { get; }
    public abstract string KeepColumn { get; }
    public abstract string DropColumn { get; }
    public abstract string UsedByTitle { get; }
    public abstract string UsualTypes { get; }
    public abstract string OnlyRenames(string engine);
    public abstract string OnlyWhenCreated(string engine);
    public abstract string NewIndex { get; }
    public abstract string CreateIndexAction { get; }
    public abstract string DropIndex { get; }
    public abstract string DropIndexAction { get; }
    public abstract string DropIndexTitle(string name);
    public abstract string NewConstraint { get; }
    public abstract string CreateConstraintAction { get; }
    public abstract string DropConstraint { get; }
    public abstract string DropConstraintAction { get; }
    public abstract string DropConstraintTitle(string name);
    public abstract string IndexCount(int count);
    public abstract string ConstraintCount(int count);
    public abstract string ConstraintsNotValid(int all, int wrong);
    public abstract string NotValidated { get; }
    public abstract string NoIndexes { get; }
    public abstract string NoConstraints { get; }
    public abstract string NoReads { get; }
    public abstract string InvalidIndex { get; }
    public abstract string ReadsNote(string since);
    public abstract string MoreAbout(string name);
    public abstract string Descending { get; }
    public abstract string ReferencedColumn { get; }
    public abstract string ReferencedTable { get; }
    public abstract string OnUpdate { get; }
    public abstract string OnDelete { get; }
    public abstract string UniqueIndex { get; }
    public abstract string WithoutLocking { get; }
    public abstract string WithoutLockingHelp { get; }
    public abstract string AlsoIndex { get; }
    public abstract string ForeignNotIndexed(string engine);
    public abstract string ForeignNotIndexedText { get; }
    public abstract string ConditionHelp { get; }
    public abstract string DropTable { get; }
    public abstract string DropView { get; }
    public abstract string DropTableAction { get; }
    public abstract string DropViewAction { get; }
    public abstract string DropTableTitle(string name);
    public abstract string DropViewTitle(string name);
    public abstract string DropViewText { get; }
    public abstract string DropTableText(long? rows, int indexes);
    public abstract string DropTableAndViews(int count);
    public abstract string ViewsDepend(int count, bool isView);
    public abstract string TablesReference(int count);
    public abstract string StopIfUsed { get; }
    public abstract string StopIfUsedText(string engine);
    public abstract string DropDependents(int count);
    public abstract string DropDependentsText(string names, bool andKeys);
    public abstract string DropReferences { get; }
    public abstract string DropReferencesText { get; }
    public abstract string ViewsWillFail { get; }
    public abstract string WriteToConfirm(string name);
    public abstract string OnlyToRead { get; }
    public abstract string LineCount(int count);
    public abstract string SaveView { get; }
    public abstract string SaveViewTitle(string name);
    public abstract string ViewLoaded { get; }
    public abstract string ViewKeepsColumns { get; }
    public abstract string ViewKeepsColumnsText { get; }
    public abstract string ViewIsMadeAgain { get; }
    public abstract string ViewIsMadeAgainText { get; }
    public abstract string MaterializedTitle { get; }
    public abstract string MaterializedText { get; }
    public abstract string OnlyOneView { get; }
    public abstract string DependsOn { get; }
    public abstract string FirstRows(long count);
    public abstract string Permissions { get; }
    public abstract string Who { get; }
    public abstract string Where { get; }
    public abstract string CanGrant { get; }
    public abstract string NoGrants { get; }
    public abstract string NoGrantsText { get; }
    public abstract string NewTable { get; }
    public abstract string NewTableLabel { get; }
    public abstract string CreateTable { get; }
    public abstract string CreateTableTitle(string name);
    public abstract string SqlToRun { get; }
    public abstract string NewTableMissing { get; }
    public abstract string NoKey { get; }
    public abstract string MakeAutomatic { get; }
    public abstract string NotAutomatic { get; }
    public abstract string MoveUp { get; }
    public abstract string MoveDown { get; }
    public abstract string ForeignKeyOf(string name);
    public abstract string MakeIndexOn(string name);
    public abstract string ViewStructure { get; }
    public abstract string ViewDefinition { get; }
    public abstract string Name(KinSQL.Desktop.Tables.TablePart part, bool isView);
    public abstract string Name(Core.Structure.ConstraintKind kind);
    public abstract string Name(Core.Structure.DefinitionKind kind);
    public abstract string Name(Core.Structure.GrantScope scope);

    public abstract string Required { get; }

    public abstract string Pid { get; }
    public abstract string ProcessesTitle { get; }
    public abstract string StatisticsTitle { get; }
    public abstract string SessionCount(int count);
    public abstract string ActiveCount(int count);
    public abstract string SearchSessions { get; }
    public abstract string Application { get; }
    public abstract string OwnSession { get; }
    public abstract string ActiveState { get; }
    public abstract string IdleState { get; }
    public abstract string IdleInTransactionState { get; }
    public abstract string WaitEvent { get; }
    public abstract string WaitType { get; }
    public abstract string CurrentQuery { get; }
    public abstract string LastQuery { get; }
    public abstract string InThisState { get; }
    public abstract string SessionTitle(long id);
    public abstract string QueryStarted { get; }
    public abstract string ClientAddress { get; }
    public abstract string WaitsFor(string ids);
    public abstract string Blocks(string ids);
    public abstract string KeepsConnection { get; }
    public abstract string CancelQueryMore { get; }
    public abstract string EndSessionMore { get; }
    public abstract string CancelQuery { get; }
    public abstract string EndSession { get; }
    public abstract string CancelQueryText { get; }
    public abstract string EndSessionText { get; }
    public abstract string StopQueryOf(long id);
    public abstract string EndSessionOf(long id);
    public abstract string RunningFor(string time);
    public abstract string StillBlocked { get; }
    public abstract string StillBlockedText(long blocker, string state, string time, long id);
    public abstract string SeeSession(long id);
    public abstract string SessionGone(long id);
    public abstract string QueryStopped(long id);
    public abstract string SessionEnded(long id);
    public abstract string OnlyOwnSessions { get; }
    public abstract string NoSessionSelected { get; }
    public abstract string NoSqlSeen { get; }
    public abstract string LessThanASecond { get; }
    public abstract string ChooseConnectionText { get; }
    public abstract string Asking { get; }
    public abstract string CouldNotRefresh { get; }
    public abstract string TotalSize { get; }
    public abstract string SizeParts { get; }
    public abstract string SizeOfFile { get; }
    public abstract string SizeOfSchema { get; }
    public abstract string Sessions { get; }
    public abstract string ActiveNow(int count);
    public abstract string CacheHits { get; }
    public abstract string CacheHitsText { get; }
    public abstract string FreeSpace { get; }
    public abstract string FreeSpaceText { get; }
    public abstract string SchemaOf(string name);
    public abstract string StorageByType { get; }
    public abstract string StorageOf(string name);
    public abstract string DataPart { get; }
    public abstract string OtherPart { get; }
    public abstract string UsedPart { get; }
    public abstract string FreePart { get; }
    public abstract string SizesByTable { get; }
    public abstract string RowsByTable { get; }
    public abstract string OrderedBySize { get; }
    public abstract string EstimatedRows { get; }
    public abstract string TotalWord { get; }
    public abstract string SizesNote { get; }
    public abstract string SqliteSizesNote { get; }
    public abstract string TableTotal(int count);
    public abstract string CopySql { get; }

    public abstract string NoConnectionHere { get; }

    public abstract string BackWord { get; }

    public abstract string Analyze { get; }
    public abstract string AnalyzeQuery { get; }
    public abstract string PlanTitle { get; }
    public abstract string RealFigures { get; }
    public abstract string OnlyEstimates { get; }
    public abstract string CopyPlan { get; }
    public abstract string BackToResults { get; }
    public abstract string PlanChoice { get; }
    public abstract string PlanningTime { get; }
    public abstract string ExecutionTime { get; }
    public abstract string RealRows { get; }
    public abstract string EstimatedCost { get; }
    public abstract string Milliseconds(double value);
    public abstract string Operation { get; }
    public abstract string TimeMs { get; }
    public abstract string LoopsWord { get; }
    public abstract string CostWord { get; }
    public abstract string PlanTimesNote { get; }
    public abstract string PlanEstimatesNote { get; }
    public abstract string Relation { get; }
    public abstract string IndexWord { get; }
    public abstract string ReturnedRows { get; }
    public abstract string DiscardedRows { get; }
    public abstract string MatchApplied { get; }
    public abstract string FilterApplied { get; }
    public abstract string Analyzing { get; }
    public abstract string PlanMeasured { get; }
    public abstract string PlanEstimated { get; }
    public abstract string PlanNotMeasured { get; }
    public abstract string PlanFailed { get; }
    public abstract string PlanInTransaction { get; }
    public abstract string NoPlanYet { get; }
    public abstract string NoPlanYetText(string keys);
    public abstract string AnalyzeOne { get; }
    public abstract string ExpandStep { get; }

    public abstract string Name(Core.Admin.PlanKind kind);

    public abstract string DiagramCrumb { get; }
    public abstract string SearchTables { get; }
    public abstract string ZoomIn { get; }
    public abstract string ZoomOut { get; }
    public abstract string ZoomReset { get; }
    public abstract string FitAll { get; }
    public abstract string Inspector { get; }
    public abstract string SelectedRelation { get; }
    public abstract string SelectedTable { get; }
    public abstract string NothingSelected { get; }
    public abstract string PrimaryKeyWord { get; }
    public abstract string ForeignKeyWord { get; }
    public abstract string DependentTable { get; }
    public abstract string Cardinality { get; }
    public abstract string OneToMany { get; }
    public abstract string OneToOne { get; }
    public abstract string RelationsOfSchema { get; }
    public abstract string RelationTotal(int count);
    public abstract string MoreColumns(int count);
    public abstract string ColumnsWord { get; }
    public abstract string ReferencesOut { get; }
    public abstract string ReferencesIn { get; }
    public abstract string OpenTableAction { get; }
    public abstract string NoTablesHere { get; }
    public abstract string NoRelations { get; }
    public abstract string DiagramHelp { get; }

    public abstract string ReferencedTableLong { get; }

    public abstract string SearchRoles { get; }
    public abstract string NewRole { get; }
    public abstract string NewAccount { get; }
    public abstract string RoleKindSuper { get; }
    public abstract string RoleKindLogin { get; }
    public abstract string RoleKindGroup { get; }
    public abstract string RoleSystem { get; }
    public abstract string ChangePassword { get; }
    public abstract string ChangePasswordAction { get; }
    public abstract string ChangePasswordOf(string name);
    public abstract string ChangePasswordText { get; }
    public abstract string MemberOfWord { get; }
    public abstract string NoGroup { get; }
    public abstract string SessionsWord { get; }
    public abstract string SessionsOf(int now, int? most);
    public abstract string ExpiresWord { get; }
    public abstract string NeverWord { get; }
    public abstract string ExpiredWord { get; }
    public abstract string CreateDatabasesWord { get; }
    public abstract string PermissionsIn(string schema);
    public abstract string PermissionsInText { get; }
    public abstract string OriginWord { get; }
    public abstract string MixedOrigin { get; }
    public abstract string DirectOrigin { get; }
    public abstract string OwnerOrigin { get; }
    public abstract string EveryoneOrigin { get; }
    public abstract string SchemaOrigin { get; }
    public abstract string ServerOrigin { get; }
    public abstract string NewMark { get; }
    public abstract string RemovedMark { get; }
    public abstract string UnsavedChanges(int count);
    public abstract string ApplyAccess(int count);
    public abstract string NoAccessChanges { get; }
    public abstract string NoAccessReadOnly { get; }
    public abstract string AccessAllowed(string privilege, string table);
    public abstract string AccessDenied(string privilege, string table);
    public abstract string AccessFrom(string origin);
    public abstract string AccessAlso(string origin);
    public abstract string CannotEnter(string role, string schema);
    public abstract string CannotEnterText { get; }
    public abstract string OnlyOwnRole { get; }
    public abstract string AccessNotChanged(int count);
    public abstract string ChooseRole { get; }
    public abstract string RoleType { get; }
    public abstract string FromHost { get; }
    public abstract string FromHostHelp { get; }
    public abstract string NewPassword { get; }
    public abstract string RepeatPassword { get; }
    public abstract string PasswordsDiffer { get; }
    public abstract string PasswordLetters { get; }
    public abstract string PasswordInClear { get; }
    public abstract string PasswordInClearText { get; }
    public abstract string RoleExists(string name);
    public abstract string CreateRoleAction { get; }
    public abstract string CreateAccountAction { get; }
    public abstract string RolesCount(int count);
    public abstract string UnsavedAccess(int count);

    public abstract string NewCopy { get; }
    public abstract string CopyContent { get; }
    public abstract string CopyAll { get; }
    public abstract string CopyStructure { get; }
    public abstract string CopyData { get; }
    public abstract string CopyFormat { get; }
    public abstract string CopyTables { get; }
    public abstract string FormatDump { get; }
    public abstract string FormatDumpHelp { get; }
    public abstract string FormatSqlHelp { get; }
    public abstract string FormatFile { get; }
    public abstract string FormatFileHelp { get; }
    public abstract string WithRoutines { get; }
    public abstract string AllTablesOf(int count);
    public abstract string SomeTables(int count, int all);
    public abstract string ChooseAllTables { get; }
    public abstract string SaveIn { get; }
    public abstract string ChooseWord { get; }
    public abstract string EqualCommand { get; }
    public abstract string UsesProgram(string program);
    public abstract string UsesNoProgram { get; }
    public abstract string LooksForProgram { get; }
    public abstract string NoProgram(string names);
    public abstract string NoProgramText(string server);
    public abstract string ChooseProgramFolder { get; }
    public abstract string CreateCopy { get; }
    public abstract string CopyingNow(string size);
    public abstract string CopyDone(string file, string size, TimeSpan time);
    public abstract string CopyFailed { get; }
    public abstract string CopyCanceled { get; }
    public abstract string CopyWarnings { get; }
    public abstract string CopyExists(string file);
    public abstract string ReplaceFile { get; }
    public abstract string CopyNeedsPlace { get; }
    public abstract string CopiesMade { get; }
    public abstract string CopiesMadeText { get; }
    public abstract string NoCopies { get; }
    public abstract string FileWord { get; }
    public abstract string DateWord { get; }
    public abstract string SizeWord { get; }
    public abstract string CopyComplete { get; }
    public abstract string CopyMissing { get; }
    public abstract string CopyChanged { get; }
    public abstract string CopyChangedText { get; }
    public abstract string RestoreWord { get; }
    public abstract string LocateWord { get; }
    public abstract string RestoreFromFile { get; }
    public abstract string RestoreTitle(string file);
    public abstract string RestoreInto(string database, string server);
    public abstract string RestoreAction { get; }
    public abstract string RestoreAdds { get; }
    public abstract string RestoreAddsText { get; }
    public abstract string RestoreReplaces { get; }
    public abstract string RestoreReplacesText { get; }
    public abstract string RestoreFileText { get; }
    public abstract string RestoreOwners { get; }
    public abstract string RestoreOwnersText { get; }
    public abstract string RestoringNow { get; }
    public abstract string RestoreDone(string file, TimeSpan time);
    public abstract string RestoreFailed { get; }
    public abstract string RestoreStopped { get; }
    public abstract string RestoreStoppedText { get; }
    public abstract string RestoreNeedsWriting { get; }
    public abstract string AuthorityNeeded { get; }
    public abstract string CopyFirst { get; }

    public abstract string CopyFormatSql { get; }
    public abstract string CopySearchTables { get; }

    public abstract string RestoreNote(string file);

    public abstract string OpenTabs { get; }

    public abstract string ConnectionAddress { get; }

    public abstract string EditNeedsWriting { get; }

    public abstract string StopNeedsWriting { get; }
    public abstract string StopNeedsWritingText { get; }
    public abstract string StopNotSent { get; }
    public abstract string StopNotSentText { get; }
    public abstract string HiddenWritesInTransaction { get; }
    public abstract string ReadsAskInTransaction { get; }

    public abstract string PartCanStay { get; }

    public abstract string IfAStatementFails { get; }

    protected string Size(long bytes) => bytes < 1024 * 1024 ? $"{Number((bytes + 1023) / 1024)} KB"
        : bytes < 1024L * 1024 * 1024 ? $"{Number(bytes / (1024 * 1024))} MB" : $"{(bytes / (1024.0 * 1024 * 1024)).ToString("0.0", new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = Separators.Decimal })} GB";

    protected string Number(long value) =>
        value.ToString("#,0", new System.Globalization.NumberFormatInfo { NumberGroupSeparator = Separators.Group });

    protected string Seconds(TimeSpan value) =>
        value.TotalSeconds.ToString("0.0", new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = Separators.Decimal }) + " s";

    /// <summary>A moment as it is read: today only with its hour.</summary>
    public string Moment(DateTimeOffset when)
    {
        var local = when.ToLocalTime();
        if (local.Date == DateTime.Today) return local.ToString("HH:mm");
        if (local.Date == DateTime.Today.AddDays(-1)) return $"{Yesterday}, {local:HH:mm}";
        return local.Year == DateTime.Today.Year ? $"{local.Day} {Months[local.Month - 1]}, {local:HH:mm}" : $"{local.Day} {Months[local.Month - 1]} {local.Year}";
    }

    /// <summary>How long something took: 24 ms, 1.2 s or 2 min 5 s.</summary>
    public string Duration(TimeSpan value) => value.TotalSeconds < 1 ? $"{Math.Max(0, Math.Round(value.TotalMilliseconds)):0} ms"
        : value.TotalMinutes < 1 ? Seconds(value) : value.TotalHours < 1 ? $"{(int)value.TotalMinutes} min {value.Seconds} s" : $"{(int)value.TotalHours} h {value.Minutes} min";

    /// <summary>What each way to encrypt does.</summary>
    public string EncryptionHelp(KinSQL.Core.Connections.Encryption encryption) => encryption switch
    {
        KinSQL.Core.Connections.Encryption.Verified => EncryptionVerifiedHelp,
        KinSQL.Core.Connections.Encryption.Authority => EncryptionAuthorityHelp,
        KinSQL.Core.Connections.Encryption.Required => EncryptionRequiredHelp,
        _ => EncryptionPreferredHelp,
    };

    /// <summary>The name that PostgreSQL gives to each one, which is the best known.</summary>
    public string ShortName(KinSQL.Core.Connections.Encryption encryption) => encryption switch
    {
        KinSQL.Core.Connections.Encryption.Verified => "verify-full",
        KinSQL.Core.Connections.Encryption.Authority => "verify-ca",
        KinSQL.Core.Connections.Encryption.Required => "require",
        _ => "prefer",
    };

    public string Count(long value) => Number(value);
    public string Bytes(long value) => Size(value);

    /// <summary>With one decimal, to compare sizes: 84.0 MB.</summary>
    public string Measure(long bytes) => bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{Decimal(bytes / 1024.0)} kB" : bytes < 1024L * 1024 * 1024 ? $"{Decimal(bytes / (1024.0 * 1024))} MB" : $"{Decimal(bytes / (1024.0 * 1024 * 1024))} GB";
    public string Percent(double part) => $"{Decimal(part * 100)} %";

    /// <summary>With some decimals, but not with the ones that say nothing.</summary>
    public string Decimal(double value, int digits = 1) => value.ToString("#,0." + new string('0', digits), new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = Separators.Decimal, NumberGroupSeparator = Separators.Group });

    /// <summary>The day and the hour of something that was read: 30 Dec 2026 · 10:42:18.</summary>
    public string Stamp(DateTimeOffset when)
    {
        var local = when.ToLocalTime();
        return $"{local.Day} {Months[local.Month - 1]} {local.Year} · {local:HH:mm:ss}";
    }

    /// <summary>A time that goes on, like the one of a clock: 00:01:24.</summary>
    public string Clock(TimeSpan time) => time.TotalSeconds < 1 ? LessThanASecond : $"{(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";

    /// <summary>Short names. The languages of the system are not in the program.</summary>
    protected abstract string[] Months { get; }

    public string Name(DatabaseEnvironment environment) => environment switch
    {
        DatabaseEnvironment.Production => Production,
        DatabaseEnvironment.Staging => Staging,
        _ => Development,
    };
}
