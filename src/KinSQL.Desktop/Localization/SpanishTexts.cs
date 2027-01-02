using KinSQL.Core.Connections;
using KinSQL.Core.Editing;
using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Core.Transfer;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Ssh;

namespace KinSQL.Desktop.Localization;

internal sealed class SpanishTexts : Texts
{
    protected override (string Group, string Decimal) Separators => (".", ",");

    public override string Engine => "Motor de base de datos";
    public override string Host => "Servidor";
    public override string Port => "Puerto";
    public override string User => "Usuario";
    public override string Password => "Contraseña";
    public override string Database => "Base de datos";
    public override string Connect => "Conectar";
    public override string HostNeeded => "Falta el servidor.";
    public override string Disconnect => "Desconectar";
    public override string Run => "Ejecutar";
    public override string Cancel => "Cancelar";

    public override string Connecting => "Conectando…";
    public override string Connected => "Conectado";
    public override string InvalidPort => "El puerto no es válido.";
    public override string ReadOnly => "Solo lectura";
    public override string Encrypted => "cifrada";
    public override string NotEncrypted => "SIN CIFRAR";
    public override string ServerTooOld => "El servidor es demasiado antiguo para rechazar cambios. Se necesita MySQL 5.7, MariaDB 10.0 o PostgreSQL 12.";
    public override string ServerUnsafe => "El servidor no rechaza cambios en una transacción de solo lectura. No se estableció la conexión.";
    public override string CannotConnect(string reason) => $"No se pudo conectar: {reason}";

    public override string Running(long rows, TimeSpan elapsed) => $"Ejecutando…  {Number(rows)} filas  ·  {Seconds(elapsed)}";
    public override string Canceling(long rows, TimeSpan elapsed) => $"Cancelando…  {Number(rows)} filas  ·  {Seconds(elapsed)}";
    public override string Rows(long rows, TimeSpan elapsed) => $"{Number(rows)} filas en {Seconds(elapsed)}";

    public override string Outcome(QueryOutcome outcome, string rows, string error) => outcome switch
    {
        QueryOutcome.Complete => rows,
        QueryOutcome.Canceled => $"Cancelada. Resultado incompleto: {rows}",
        QueryOutcome.TooLarge => $"Se agotó el espacio para datos temporales. Resultado incompleto: {rows}",
        QueryOutcome.Unknown => $"Se perdió la conexión al cancelar. La consulta puede seguir en marcha en el servidor. Resultado incompleto: {rows}\n{error}",
        _ => $"Error: {error}\nResultado incompleto: {rows}",
    };

    public override string Refused(Refusal refusal) => refusal.Reason switch
    {
        RefusalReason.Empty => "No hay ninguna consulta que ejecutar.",
        RefusalReason.SeveralStatements => "Solo se puede ejecutar una consulta a la vez.",
        RefusalReason.ControlCharacters => "La consulta contiene caracteres de control.",
        RefusalReason.ExecutableComment => "La conexión es de solo lectura y no permite comentarios que el servidor ejecuta, como /*! … */.",
        RefusalReason.WritesFile => "La conexión es de solo lectura y no permite escribir archivos en el servidor.",
        RefusalReason.LocksRows => "La conexión es de solo lectura y no permite bloquear filas.",
        RefusalReason.HasEffects => $"La conexión es de solo lectura y no permite {refusal.Word}, que cambia el servidor.",
        RefusalReason.TransactionControl => $"{refusal.Word} controla transacciones de una forma no admitida. Sí se admiten BEGIN, COMMIT y ROLLBACK solos, y los botones.",
        RefusalReason.CommitsTransaction => "El servidor guardaría la transacción abierta antes de ejecutar esta sentencia. Primero hay que confirmarla o deshacerla.",
        RefusalReason.NotGuarded => "Con una transacción abierta, el servidor no puede garantizar que esta consulta solo lea. No se ejecutó.",
        RefusalReason.ReadOnlyConnection => "La conexión es de solo lectura.",
        RefusalReason.OtherMarks => $"La consulta tiene parámetros como :nombre y también {refusal.Word}, que tomaría el valor de uno de ellos. Usa solo parámetros con nombre.",
        RefusalReason.NotSupported => $"{refusal.Word} no se admite aquí.",
        _ => refusal.Word.Length > 0
            ? $"La conexión es de solo lectura y no permite {refusal.Word}."
            : "La conexión es de solo lectura y no permite esta instrucción.",
    };

    public override string Results => "Resultados";
    public override string ResultsSize(long rows, int columns) => $"{Number(rows)} filas, {columns} columnas";
    public override string Cell(long row, string column, string value) => $"Fila {row}, {column}: {value}";

    public override string NothingHere => "No hay nada";
    public override string ChooseConnection => "Elige una conexión para esta pestaña.";
    public override string NewConnection => "Nueva conexión";
    public override string EditConnection => "Editar conexión";
    public override string ConnectionName => "Nombre";
    public override string Environment => "Entorno";
    public override string Staging => "Pruebas";
    public override string Production => "Producción";
    public override string DatabaseFile => "Archivo de la base de datos";
    public override string Browse => "Buscar…";
    public override string Save => "Guardar";
    public override string GoBack => "Cancelar";
    public override string Edit => "Editar…";
    public override string Delete => "Eliminar";
    public override string Replace => "Reemplazar";
    public override string NameNeeded => "Falta el nombre.";
    public override string DatabaseNeeded => "Falta el archivo de la base de datos.";
    public override string NewQuery => "Nueva consulta";
    public override string ViewRows => "Ver filas";
    public override string CopyName => "Copiar nombre";
    public override string Refresh => "Actualizar";
    public override string Filter => "Filtrar tablas";
    public override string Explorer => "Explorador";
    public override string Saved => "Guardadas";
    public override string History => "Historial";
    public override string Search => "Buscar";
    public override string ClearHistory => "Borrar historial";
    public override string ClearHistoryQuestion => "Se borrará todo el historial.";
    public override string RunAll => "Ejecutar todo";
    public override string SaveQuery => "Guardar consulta";
    public override string OpenFile => "Abrir archivo…";
    public override string CloseTab => "Cerrar pestaña";
    public override string RunningQuestion(string tab) => $"{tab} sigue en marcha. Se cancelará.";
    public override string Stopped => "Cancelado.";
    public override string DefaultSchema => "Esquema por defecto";
    public override string NoConnection => "Sin conexión";
    public override string NoTabs => "No hay consultas abiertas";
    public override string FindText => "Buscar en el texto";
    public override string NewerData => "Los datos locales son de una versión posterior de KinSQL. No se guardan pestañas, historial ni conexiones.";
    public override string OtherWindow => "Hay otro KinSQL abierto. Las pestañas de esta ventana no se guardan.";
    public override string CannotUseData(string reason) => $"Los datos locales no se pueden usar, así que no se guarda nada: {reason}";
    public override string CannotSave(string reason) => $"No se pudieron guardar los datos locales: {reason}";
    public override string CannotOpenFile(string reason) => $"No se pudo abrir el archivo: {reason}";
    public override string FileTooLarge => "es demasiado grande para editarlo.";
    public override string QueryTitle(int number) => $"Consulta {number}";
    public override string DeleteConnection(string name) => $"La conexión {name} se eliminará de KinSQL. La base de datos no cambia.";
    public override string DeleteQuery(string name) => $"La consulta guardada {name} se eliminará.";
    public override string ReplaceQuery(string name) => $"Ya existe una consulta guardada con el nombre {name}.";
    public override string ConnectTo(string name) => $"Conectar a {name}";
    public override string NoMatches => "Sin resultados";

    public override string SavePassword => "Guardar en el almacén de contraseñas del sistema";
    public override string NoStore => "Este sistema no tiene almacén de contraseñas, así que se piden cada vez.";
    public override string Trust => "Confiar";
    public override string ForgetHosts => "Olvidar servidores SSH";
    public override string ForgetHostsQuestion => "Se olvidarán las claves de los servidores SSH de esta conexión. La próxima vez habrá que aceptar cada servidor de nuevo.";
    public override string SshTunnel => "Túnel SSH";
    public override string SshLoginLabel => "Iniciar sesión con";
    public override string SshAgent => "Agente SSH";
    public override string Certificates => "Certificados";
    public override string SshIncomplete => "El servidor SSH necesita servidor, un puerto válido, usuario y, para entrar con una clave, su archivo.";
    public override string CertificateIncomplete => "Un certificado del usuario necesita su clave, y la clave su certificado.";
    public override string FileMissing(string file) => $"No existe el archivo {file}";
    public override string PasswordOf(string who) => $"Contraseña de {who}";
    public override string PassphraseOf(string file) => $"Frase de paso de la clave {file}";
    public override string TrustQuestion(HostKey key) => $"El servidor SSH {key.Host}:{key.Port} no es conocido.\n\n{key.Type}\n{key.Fingerprint}\n\nCompárala con la que da el administrador. Si es distinta, alguien podría estar leyendo la conexión.";
    public override string HostNotTrusted(HostKey key) => $"No se aceptó el servidor SSH {key.Host}.";
    public override string HostChanged(HostKey key) => $"LA CLAVE DEL SERVIDOR SSH {key.Host} HA CAMBIADO. Alguien podría estar en medio de la conexión, así que no se hizo. Clave nueva: {key.Fingerprint}. Si el administrador confirma el cambio, usa Olvidar servidores SSH, o corrige el archivo known_hosts de OpenSSH.";
    public override string Copy => "Copiar";
    public override string EditCell => "Editar valor";
    public override string SetNull => "Poner NULL";
    public override string AddRow => "Añadir fila";
    public override string DeleteRow => "Borrar fila";
    public override string KeepRow => "No borrar la fila";
    public override string DefaultValue => "auto";
    public override string SaveChanges => "Guardar cambios";
    public override string DiscardEdits => "Descartar cambios";
    public override string GoOn => "Continuar";
    public override string CloseAnyway => "Cerrar de todos modos";
    public override string Writing => "Cambios permitidos";
    public override string AllowWriting => "Permitir cambios";
    public override string StopWriting => "Volver a solo lectura";
    public override string Begin => "Iniciar transacción";
    public override string BeginTip => "Sin una transacción, cada sentencia se guarda al terminar.";
    public override string Commit => "Confirmar";
    public override string Rollback => "Deshacer";
    public override string Understood => "Entendido";
    public override string TransactionOpen => "Transacción abierta";
    public override string TransactionLost => "Transacción terminada";
    public override string TransactionStarted => "Transacción iniciada. Nada se guarda hasta confirmarla.";
    public override string TransactionSaved => "Transacción confirmada: los cambios están guardados.";
    public override string TransactionUndone => "Transacción deshecha: no se guardó nada.";
    public override string NoTransaction => "No hay ninguna transacción abierta.";
    public override string NotAllUndone => "La transacción se deshizo, pero algunas tablas no pueden deshacer cambios, y ahí quedaron GUARDADOS. Las tablas MyISAM son así.";
    public override string StateLost => "Se perdió la conexión, y con ella sus ajustes y tablas temporales. La sentencia no se ejecutó. La siguiente usa una conexión nueva.";
    public override string SavingEdits => "Guardando cambios…";
    public override string EditsCanceled => "Cancelado. No se guardó ningún cambio.";
    public override string CommitUnknown(string error) => $"SE PERDIÓ LA CONEXIÓN AL GUARDAR. No se sabe si los cambios quedaron guardados. Compruébalo antes de intentarlo de nuevo.\n{error}";
    public override string CommitFailed(bool isOpen, string error) => isOpen ? $"El servidor no guardó la transacción, y sigue abierta: {error}" : $"El servidor se negó a guardar, y deshizo todo: {error}";
    public override string LostTransaction(TransactionState state, string error) => (state == TransactionState.Ended ? "Una sentencia terminó la transacción desde dentro. Lo anterior puede haber quedado guardado: compruébalo." : "La transacción se perdió antes de confirmarla. El servidor la deshace, salvo en tablas que no pueden deshacer, como las MyISAM.") + (error.Length > 0 ? $"\n{error}" : "");
    public override string EditsFailed(string error) => $"No se guardó ningún cambio: {error}";
    public override string EditsNotUndone(string error) => $"Los cambios se deshicieron, pero alguna tabla no puede deshacer, y ahí quedaron GUARDADOS. Compruébalo.\n{error}";
    public override string KeptInAnotherWay(IReadOnlyList<KeptValue> values) =>
        "El servidor guarda algunos valores de otra forma: " + string.Join(", ", values.Take(5).Select(value => $"{value.Column} {value.Written ?? "NULL"} → {value.Kept ?? "NULL"}")) + (values.Count > 5 ? $" y {values.Count - 5} más." : ".");
    public override string RunAgainToEdit => "La conexión de estas filas se cerró. Para editarlas hay que ejecutar la consulta de nuevo.";
    public override string EditsSaved(int count) => count == 1 ? "1 cambio guardado." : $"{Number(count)} cambios guardados.";
    public override string EditsInTransaction(int count) => $"{Number(count)} cambios hechos en la transacción abierta. Se guardan al confirmarla.";
    public override string PendingEdits(int count) => count == 1 ? "1 cambio sin guardar" : $"{Number(count)} cambios sin guardar";
    public override string DiscardEditsQuestion(int count) => count == 1 ? "Hay 1 cambio en las filas sin guardar, y se perderá." : $"Hay {Number(count)} cambios en las filas sin guardar, y se perderán.";
    public override string OpenTransactionQuestion(string tab) => $"{tab} tiene una transacción abierta. Sus cambios se desharán.";
    public override string AllowWritingQuestion(string name) => $"{name} es PRODUCCIÓN. Sus pestañas podrán cambiar datos, y cada cambio pedirá confirmación. Vuelve a solo lectura al cerrar KinSQL.";
    public override string ConfirmEdits(int count, string name, bool isProduction) => $"{(isProduction ? "PRODUCCIÓN. " : "")}{(count == 1 ? "1 cambio" : $"{Number(count)} cambios")} en {name}. Se hacen todos, o ninguno:";
    public override string ConfirmWrites(int count, string name, bool isProduction, bool isBroad) => $"{(isProduction ? "PRODUCCIÓN. " : "")}{(count == 1 ? "1 sentencia cambia" : $"{Number(count)} sentencias cambian")} {name}.{(isBroad ? " Hay alguna que borra un objeto o cambia TODAS las filas de una tabla." : "")}";
    public override string HiddenWrite(string name) => $"Esta consulta cambia datos en {name}, y el servidor la rechazó como lectura. Todavía no se hizo nada.";
    public override string ConfirmReads(int count, string name, string address, bool isProduction) =>
        $"{(isProduction ? "PRODUCCIÓN. " : "")}Con una transacción abierta, {name} ({address}) no puede garantizar que {(count == 1 ? "esta consulta solo lea" : $"estas {Number(count)} consultas solo lean")}: una función o una vista puede cambiar datos. Todavía no se {(count == 1 ? "ejecutó" : "ejecutaron")}.";
    public override string NotReadAgain => "Las filas no se leyeron de nuevo: son las de antes de los cambios. Para editarlas hay que ejecutar la consulta otra vez.";
    public override string Conflict(ConflictReason reason, long row, string detail) => "No se guardó ningún cambio. " + reason switch { ConflictReason.Gone => $"La fila {Number(row)} ya no está en el servidor, o su clave cambió.", ConflictReason.Changed => $"Alguien cambió {detail} de la fila {Number(row)} después de leerla. Ejecuta la consulta otra vez para verlo.", _ => $"El cambio de la fila {Number(row)} afectaría a {detail} filas y no a 1." };
    public override string NotEditable(NotEditableReason reason) => "Estas filas no se pueden editar: " + reason switch { NotEditableReason.NoKey => "la tabla no tiene clave primaria ni única.", NotEditableReason.KeyNotShown => "la clave de la tabla no está en el resultado.", NotEditableReason.CannotUndo => "el motor de la tabla no puede deshacer cambios.", _ => "no son directamente las de una tabla." };
    private const string MayRemain = "Parte de lo que hizo la sentencia puede haber quedado GUARDADA: compruébalo.";

    public override string WriteOutcome(QueryOutcome outcome, QueryRun run, long? rows, TransactionState transaction, string error)
    {
        var done = (run.Affected is { } affected ? $"{Number(affected)} filas cambiadas" : "Hecho") + $" en {Duration(run.Elapsed)}"
            + (rows is { } count ? $"  ·  {Number(count)} filas" : "") + (run.IsTruncated ? "  ·  no se muestran todas las filas" : "")
            + (run.MoreResults > 0 ? $"  ·  no se muestran {run.MoreResults} resultados más" : "");
        return outcome switch
        {
            QueryOutcome.Complete => transaction switch
            {
                TransactionState.Open => $"{done}. No se guarda hasta confirmar la transacción.",
                TransactionState.Ended => $"{done}. {LostTransaction(transaction, "")}",
                _ => $"{done}. Guardado.",
            },
            QueryOutcome.Canceled => "Cancelada. El servidor confirmó que se detuvo" + run.WasUndone switch
            {
                true => ", y deshizo lo que la sentencia había hecho.",
                false => $". {MayRemain}",
                null => ". Lo que la sentencia había hecho se deshizo, salvo en tablas que no pueden deshacer, como las MyISAM.",
            },
            QueryOutcome.Failed when run.WasUndone == false => $"Error: {error}\n{MayRemain}",
            QueryOutcome.Unknown => CommitUnknown(error),
            _ => $"Error: {error}",
        };
    }
    public override string Kind(SuggestionKind kind) => kind switch
    {
        SuggestionKind.Table => "tabla",
        SuggestionKind.View => "vista",
        SuggestionKind.Schema => "esquema",
        SuggestionKind.Alias => "tabla",
        SuggestionKind.Function => "función",
        SuggestionKind.Snippet => "fragmento",
        _ => "",
    };

    public override string ExportResult => "Exportar…";
    public override string Export => "Exportar";
    public override string ExportTip => "Escribe en un archivo las filas cargadas, o todas si se vuelve a ejecutar la consulta";
    public override string ExportTable => "Exportar tabla…";
    public override string ImportCsv => "Importar CSV…";
    public override string Import => "Importar";
    public override string RunFile => "Ejecutar archivo SQL…";
    public override string ChooseFile => "Elegir archivo…";
    public override string Format => "Formato";
    public override string Separator => "Separador";
    public override string TabCharacter => "Tabulador";
    public override string TableNeeded => "Falta el nombre de la tabla.";
    public override string Encoding => "Codificación";
    public override string FirstRowHasNames => "La primera fila tiene los nombres de las columnas";
    public override string EmptyIsNull => "Un valor vacío es NULL";
    public override string WhereItGoes => "Dónde va cada valor:";
    public override string NoColumns => "No se eligió ninguna columna.";
    public override string FileIsEmpty => "El archivo no tiene nada que ejecutar o importar.";
    public override string FileHasParameters(string name, long line) => $"No se ejecutó nada: la sentencia de la línea {Number(line)} tiene el parámetro :{name}, y un archivo no puede pedir valores. Ábrelo en el editor, o desactiva los parámetros en las preferencias.";

    public override string ParametersTitle => "Valores de los parámetros";
    public override string Snippets => "Fragmentos";
    public override string SnippetCount(int count) => $"Fragmentos · {count}";
    public override string InsertSnippet => "Insertar";
    public override string NewSnippet => "Nuevo fragmento";
    public override string EditSnippet => "Editar fragmento";
    public override string SaveAsSnippet => "Guardar como fragmento";
    public override string SnippetName => "Nombre";
    public override string SnippetEngine => "Motor";
    public override string AllEngines => "Todos los motores";
    public override string SnippetHelp => "${nombre} es un lugar para completar. Al insertarlo, la tecla Tab pasa de uno al siguiente.";
    public override string SnippetNeedsText => "Falta el SQL.";
    public override string SnippetTooLong(int most) => $"Un fragmento puede tener hasta {Number(most)} caracteres.";
    public override string SnippetExists(string name) => $"Ya existe un fragmento con el nombre {name} para este motor.";
    public override string SnippetHasSecret => "Parece tener una contraseña, y los fragmentos se guardan como están escritos. Un parámetro como :password puede ir en su lugar.";
    public override string DeleteSnippet(string name) => $"El fragmento {name} se eliminará.";
    public override string NoSnippets => "Todavía no hay fragmentos";
    public override string NoSnippetsText => "Un fragmento es un trozo de SQL con nombre. Se inserta desde las sugerencias del editor o desde la búsqueda, y nunca se ejecuta solo.";
    public override string ParametersSubtitle(int count, string connection, bool isProduction) => $"{(isProduction ? "PRODUCCIÓN. " : "")}{(count == 1 ? "1 valor" : $"{Number(count)} valores")} para {connection}. Todavía no se ejecutó nada.";
    public override string ParametersHelp => "Los valores se envían aparte del SQL, y se olvidan al cerrar la pestaña. Mayús+Intro escribe un salto de línea.";
    public override string ParameterName => "Nombre";
    public override string ParameterValue => "Valor";
    public override string ParameterType => "Tipo";
    public override string Name(Core.Sql.ParameterType type) => type switch { Core.Sql.ParameterType.Integer => "número entero", Core.Sql.ParameterType.Decimal => "decimal exacto", Core.Sql.ParameterType.Date => "fecha", Core.Sql.ParameterType.DateTime => "fecha y hora", Core.Sql.ParameterType.Boolean => "verdadero o falso", _ => "texto" };
    public override string HowToWrite(Core.Sql.ParameterType type) => type switch { Core.Sql.ParameterType.Integer => "42", Core.Sql.ParameterType.Decimal => "1234.50", Core.Sql.ParameterType.Date => "2026-12-31", Core.Sql.ParameterType.DateTime => "2026-12-31 23:59:59", Core.Sql.ParameterType.Boolean => "true", _ => "" };
    public override string WrongValue(string name, Core.Sql.ParameterType type) => $":{name} necesita un valor de tipo {Name(type)}, escrito como {HowToWrite(type)}.";
    public override string TooManyDigits(string name) => $":{name} tiene más dígitos de los que se pueden enviar sin perder alguno.";
    public override string Confidential => "Confidencial";
    public override string ConfidentialTip => "No se muestra aquí, en las confirmaciones ni en los mensajes";
    public override string ConfidentialValue => "confidencial";
    public override string NullTip => "Sin valor, que no es lo mismo que un texto vacío";
    public override string EmptyValue => "texto vacío";
    public override string Characters(int count) => $"{Number(count)} caracteres";
    public override string ParameterPlace => "Un parámetro solo puede estar en el lugar de un valor, y no en el de un nombre o una palabra de SQL.";
    public override string ParameterNeedsType => "El servidor no sabe de qué tipo es un parámetro. Escríbelo después del nombre, como :nombre::text.";
    public override string UseParameters => "Pedir los valores de los parámetros";
    public override string UseParametersText => "Lo que se escribe como :nombre es un parámetro. Si se desactiva, se envía al servidor tal como está.";
    public override string NotUtf8 => "El archivo no está en UTF-8. Para un CSV se puede elegir otra codificación.";
    public override string ColumnNumber(int number) => $"Columna {number}";
    public override string ColumnTwice(string name) => $"La columna {name} se eligió dos veces.";
    public override string ColumnIsGenerated(string name) => $"El servidor calcula {name}, así que no se puede escribir.";
    public override string AllOrNothing => "Todo o nada: un error deshace todo";
    public override string StopAtError => "Como dice el archivo: un error lo detiene, y lo hecho se queda";
    public override string LeaveWrongRows => "Guardar las filas correctas, y dejar las erróneas en otro archivo";
    public override string ScriptCannotUndo => "El archivo tiene sentencias que el servidor guarda al instante, como CREATE TABLE en MySQL, así que no puede ser todo o nada.";
    public override string TableCannotUndo => "El motor de la tabla no puede deshacer cambios, así que no puede ser todo o nada.";
    public override string StoppingFile => "Cancelando…";
    public override string ReadingFile(long percent) => $"Leyendo el archivo, todavía no se ejecuta nada: {percent} %";
    public override string Exporting(long rows, long bytes, TimeSpan elapsed) => $"Exportando: {Number(rows)} filas, {Size(bytes)}, {Seconds(elapsed)}";
    public override string Exported(long rows, long bytes, TimeSpan elapsed, string path) => $"{Number(rows)} filas exportadas ({Size(bytes)}) en {Seconds(elapsed)} a {path}";
    public override string ExportCanceled => "Cancelado. No quedó ningún archivo.";
    public override string ExportFailed(string error) => $"No quedó ningún archivo: {error}";
    public override string ImportNote(string file, string table) => $"-- Se importó {file} en {table}";
    public override string RunFileNote(string file) => $"-- Se ejecutó {file}";
    public override string RunFileQuestion(string file, string connection, string schema, bool isProduction, ScriptSummary summary) =>
        $"{(isProduction ? "PRODUCCIÓN. " : "")}{file} tiene {Number(summary.Statements)} sentencias para {connection}{(schema.Length > 0 ? $", {schema}" : "")}."
        + (summary.Broad > 0 ? $" {Number(summary.Broad)} de ellas borran un objeto o cambian TODAS las filas de una tabla." : "");

    private string Things(bool isRows, long count) => isRows ? $"{Number(count)} filas" : $"{Number(count)} sentencias";

    public override string Importing(bool isRows, long done, long rejected, long percent, TimeSpan elapsed) =>
        $"{percent} %: {Things(isRows, done)}{(rejected > 0 ? $", {Number(rejected)} no aceptadas" : "")}, {Seconds(elapsed)}";

    public override string Imported(bool isRows, ImportResult result, long rejected, string rejectedPath, TimeSpan elapsed, string error) =>
        result.Outcome switch
        {
            ImportOutcome.Complete => $"{Things(isRows, result.Saved)} {(isRows ? "importadas" : "ejecutadas")} en {Seconds(elapsed)}. Guardado.",
            ImportOutcome.Canceled => $"Cancelado. {SavedPart(isRows, result)}",
            ImportOutcome.Unknown => $"SE PERDIÓ LA CONEXIÓN AL GUARDAR. {SavedPart(isRows, result)} No se sabe si las siguientes {Number(Math.Max(1, result.Doubtful))} quedaron guardadas. Compruébalo antes de intentarlo de nuevo.\n{error}",
            _ => $"Se detuvo{(result.Line > 0 ? $" en la línea {Number(result.Line)}" : "")}. {SavedPart(isRows, result)}\n{error}",
        } + (rejected > 0 ? $"\n{Number(rejected)} filas no se aceptaron. Están en {rejectedPath}, con el motivo de cada una." : "");

    private string SavedPart(bool isRows, ImportResult result) => result.Saved == 0 ? "No se guardó nada." : $"{Things(isRows, result.Saved)} quedaron GUARDADAS.";

    public override string About => "Acerca de KinSQL";
    public override string AboutText => "Libre y de código abierto, con la Mozilla Public License 2.0. Sin cuenta y sin telemetría.";
    public override string Licenses => "Licencias";
    public override string FindUpdate => "Buscar una versión más reciente";
    public override string UpdateNote => "Buscar una versión conecta con github.com. Nunca ocurre por sí solo.";
    public override string NotInstalled(string address) => $"Esta copia no se instaló con el instalador, así que se actualiza a mano desde {address}";
    public override string UpdateFailed(string error) => $"La actualización no funcionó, y nada cambió: {error}";
    public override string FindingUpdate => "Buscando…";
    public override string IsLastVersion => "Esta es la última versión.";
    public override string UpdateFound(string version) => $"La versión {version} está disponible.";
    public override string DownloadUpdate => "Descargarla";
    public override string DownloadingUpdate(int percent) => $"Descargando: {percent} %";
    public override string UpdateReady => "Está descargada. Se instala al reiniciar KinSQL.";
    public override string RestartNow => "Reiniciar ahora";

    public override string Close => "Cerrar";
    public override string Connections => "Conexiones";
    public override string Tools => "Herramientas";
    public override string Tables => "Tablas";
    public override string Views => "Vistas";
    public override string Preferences => "Preferencias";
    public override string SearchObjects => "Buscar objetos…";
    public override string NoConnections => "Aún no hay conexiones";
    public override string NoConnectionsText => "Las bases de datos que guardes aparecerán aquí.";
    public override string Minimize => "Minimizar";
    public override string Maximize => "Maximizar";
    public override string RestoreSize => "Restaurar";
    public override string ShowSide => "Mostrar u ocultar conexiones";
    public override string Offline => "Sin conexión";
    public override string NoConnectionsShort => "Sin conexiones";
    public override string Position(int line, int column) => $"Ln {line}, Col {column}";
    public override string WelcomeTitle => "Conecta tu primera base de datos";
    public override string WelcomeText => "KinSQL se conecta directamente desde este equipo a tu servidor. No necesitas crear una cuenta.";
    public override string ReadyTitle => "Por dónde seguir";
    public override string ReadyText => "Abre una conexión a la izquierda o empieza una consulta.";
    public override string PasteAddress => "O pega una cadena de conexión";
    public override string PasteAddressText => "Si incluye la contraseña, KinSQL la separa y pregunta si se guarda.";
    public override string AddressNotValid => "No es una cadena de conexión como postgresql://usuario@servidor:5432/base.";
    public override string AddressExample => "postgresql://usuario@servidor:5432/base";
    public override string Continue => "Continuar";
    public override string SearchOrRun => "Buscar o ejecutar un comando";
    public override string FindObject => "Buscar una tabla, una columna o un índice";
    public override string GoToLastTab => "Volver a la última pestaña";
    public override string GoForward => "Volver adelante";
    public override string FollowKey => "Ir a la fila a la que se refiere";
    public override string SeeReferring => "Ver las filas que se refieren a esta…";
    public override string KeysOfRow => "Claves foráneas de esta tabla";
    public override string ReferringTitle => "Filas que se refieren a esta";
    public override string FindKey => "Buscar una tabla o una columna…";
    public override string NoKeys => "Esta tabla no tiene claves foráneas.";
    public override string NothingRefers => "Ninguna clave foránea se refiere a esta tabla.";
    public override string ReferringNote => "Las tablas que esta cuenta no puede ver no aparecen en la lista.";
    public override string SelectARow => "Selecciona antes una fila.";
    public override string KeyNotSaved => "Esta fila tiene un cambio en la clave que aún no está guardado.";
    public override string FollowTo(string table) => $"Ir a su fila en {table}";
    public override string FollowToOne(string tables) => $"Elegir a dónde ir: {tables}";
    public override string BackTo(string title) => $"Volver a {title}";
    public override string KeyHasNull(string column, bool isReferred) => isReferred ? $"{column} es NULL, así que ninguna fila se refiere a esta." : $"{column} es NULL, así que no se refiere a ninguna fila.";
    public override string KeyNotExact(string column) => $"El valor de {column} no se puede comparar con exactitud, así que no se ha buscado nada.";
    public override string KeyNotShown(string column) => $"{column} es parte de la clave y no está en estas filas.";
    public override string KeyNoTarget(string table) => $"{table} no existe, o esta cuenta no puede verla.";
    public override string SearchEverything => "Buscar en toda la conexión";
    public override string OpenSqlFile => "Abrir un archivo SQL";
    public override string AllShortcuts => "Ver todos los atajos";

    public override string Page(Shell.PageKind kind) => kind switch
    {
        Shell.PageKind.Connections => "Conexiones",
        Shell.PageKind.History => "Historial",
        Shell.PageKind.Preferences => "Preferencias",
        Shell.PageKind.Diagram => "Modelo relacional",
        Shell.PageKind.Statistics => "Estadísticas",
        Shell.PageKind.Processes => "Procesos",
        Shell.PageKind.Plan => "Análisis de consulta",
        Shell.PageKind.Roles => "Roles y permisos",
        _ => "Copias de seguridad",
    };

    public override string ShiftKey => "Mayús";
    public override string SpaceKey => "Espacio";
    public override string RunQuery => "Ejecutar la consulta";
    public override string RunSelectionOrAll => "Ejecutar la selección o todo";
    public override string Stop => "Detener";
    public override string FormatSql => "Formatear el SQL";
    public override string FormatText => "Formatear";
    public override string NewQueryTab => "Nueva pestaña de consulta";
    public override string NextTab => "Pestaña siguiente";
    public override string PreviousTab => "Pestaña anterior";
    public override string ReviewChanges => "Revisar cambios";
    public override string Connection => "Conexión";
    public override string Schema => "Esquema";
    public override string TransactionOpenText => "Lo que se cambió solo se ve aquí hasta que se guarde.";
    public override string StopTrying => "Detener intentos";
    public override string ReconnectNow => "Reconectar ahora";
    public override string Previous => "Anterior";
    public override string Next => "Siguiente";
    public override string ResizeResults => "Tamaño de los resultados";
    public override string FilterResults => "Filtrar resultados…";

    public override string ShowValue => "Mostrar u ocultar el valor completo";
    public override string SeeWholeValue => "Ver el valor completo";
    public override string ResizeValue => "Ancho del panel del valor";
    public override string CloseValue => "Cerrar el panel del valor";
    public override string ValueOrRecord => "Lo que muestra el panel";
    public override string RecordWord => "Registro";
    public override string NoCell => "Ninguna celda seleccionada";
    public override string NoCellText => "Aquí se ve completo el valor de la celda seleccionada.";
    public override string ValueNotRead => "No se puede leer el valor";
    public override string PlainText => "Texto";
    public override string LongText => "Texto largo";
    public override string OnlySpaces => "Solo espacios";
    public override string EmptyText => "Texto vacío";
    public override string EmptyTextHelp => "Tiene 0 caracteres. No es NULL.";
    public override string Binary => "Binario";
    public override string EmptyBinary => "Binario vacío";
    public override string EmptyBinaryHelp => "Tiene 0 bytes. No es NULL.";
    public override string NullHelp => "No hay ningún valor. No es un texto vacío.";
    public override string NoValueYet => "Todavía no hay nada escrito. El servidor decide el valor al guardar la fila.";
    public override string NotSavedYet => "Sin guardar";
    public override string NotSavedHelp => "Es el valor editado. El servidor todavía tiene el anterior.";
    public override string NotJson => "JSON no válido";
    public override string JsonShape => "Cómo se muestra el JSON";
    public override string Indented => "Con sangría";
    public override string AsReceived => "Original";
    public override string CopyExact => "Copiar el valor exacto";
    public override string CopyAsSeen => "Copiar como se ve";
    public override string SaveValue => "Guardar el valor en un archivo";
    public override string CopiedWithNul => "Copiado. Contiene el carácter NUL: muchos programas solo pegan lo que hay antes.";
    public override string NotCopied => "El portapapeles no está disponible";
    public override string TooLongToCopy => "Demasiado grande para el portapapeles. Se puede guardar en un archivo.";
    public override string Saving => "Guardando…";
    public override string PartWord => "Parte";
    public override string PreviousPart => "Parte anterior";
    public override string NextPart => "Parte siguiente";
    public override string RowNumber(long row) => $"Fila {Number(row)}";
    public override string Characters(long count) => count == 1 ? "1 carácter" : $"{Number(count)} caracteres";
    public override string ByteCount(long count) => count == 1 ? "1 byte" : $"{Number(count)} bytes";
    public override string NotJsonText(long line, long at) => $"Parece JSON, pero deja de serlo en la línea {Number(line)}, byte {Number(at)}. Se muestra como texto.";
    public override string PartsCount(int count) => $"de {Number(count)}";
    public override string PartRange(long first, long last, long all) => $"Bytes {Number(first)}–{Number(last)} de {Number(all)}";
    public override string ValueSaved(string file) => $"Guardado en {file}";

    public override string CopyError => "Copiar error";
    public override string Messages => "Mensajes";
    public override string InProgress => "En curso";
    public override string OneError => "1 error";
    public override string RowCount(long rows) => rows == 1 ? "1 fila" : $"{Number(rows)} filas";
    public override string CanEditRows => "Las filas se pueden editar: F2 o doble clic en una celda.";
    public override string StatementDone => "Sentencia completada";
    public override string NothingYet => "Aquí verás las filas";
    public override string NothingYetText(string run, string all) => $"Ejecuta la consulta con {run}, o todo con {all}.";
    public override string StillWorking => "El servidor sigue trabajando";
    public override string StillWorkingText => "Todavía no ha devuelto filas. Mientras tanto se puede usar otra pestaña: cada una tiene su propia sesión.";
    public override string ServerSession(int id) => $"Sesión {id} del servidor";
    public override string NoRowsTitle => "La consulta no devolvió filas";
    public override string NoRowsText => "Se ejecutó sin errores. Ninguna fila cumple sus condiciones.";
    public override string CanceledTitle => "La consulta se detuvo";
    public override string FailedTitle => "El servidor no aceptó la sentencia";
    public override string MissingColumn(string name) => $"La columna «{name}» no existe";
    public override string MissingTable(string name) => $"La tabla «{name}» no existe";
    public override string WrongSyntax => "El SQL no está bien escrito";
    public override string ErrorPlace(int line, int column) => $"Línea {line}, columna {column}.";
    public override string SimilarColumn(string table, string name) => $"La tabla {table} tiene una columna parecida: {name}.";
    public override string SimilarTable(string name) => $"Hay una tabla con un nombre parecido: {name}.";
    public override string ChangeTo(string name) => $"Cambiar por {name}";
    public override string GoToLine(int line) => $"Ir a la línea {line}";
    public override string ServerAnswer => "Respuesta del servidor";
    public override string ErrorCode => "Código del error";
    public override string Range(long first, long last, long all) => $"{Number(first)}-{Number(last)} de {Number(all)}";
    public override string FilteredRange(long first, long last, long all, bool isCut) => $"{Number(first)}-{Number(last)} de {Number(all)}{(isCut ? "+" : "")} con el texto";
    public override string TooLongToFormat => "El texto es demasiado largo para formatearlo. Se puede seleccionar una parte.";
    public override string LostConnection(string address) => $"Se perdió la conexión con {address}";
    public override string TextIsSaved => "El SQL está guardado en este equipo.";
    public override string NothingWasOpen => "No había ninguna transacción abierta.";
    public override string RowsOf(DateTimeOffset when) => $"Datos de las {Moment(when)}";
    public override string NextTry(int seconds, int number, int all) => $"Nuevo intento en {seconds} s ({number} de {all}).";
    public override string Reconnecting => "Conectando de nuevo…";
    public override string NoMoreTries => "No se está intentando conectar.";
    public override string RowsInCatalog => "Filas, según el catálogo";
    public override string Around(long rows) => $"≈ {Number(rows)}";
    public override string NotKnown => "No se sabe";
    public override string NoWhere(string word) => $"Este {word} no tiene WHERE";
    public override string ChangesAll(string table) => $"Cambiará todas las filas de {table}.";
    public override string DeletesAll(string table) => $"Borrará todas las filas de {table}.";
    public override string WholeTableInTransaction => "En una transacción puedes revisar el resultado y elegir después entre COMMIT y ROLLBACK. Hasta entonces, las filas quedan bloqueadas para otras sesiones.";
    public override string WholeTableAtOnce => "No se podrá deshacer desde aquí.";
    public override string RunInTransaction => "Ejecutar en transacción";
    public override string RunWithoutTransaction => "Ejecutar sin transacción";
    public override string PalettePlaceholder => "Una tabla, una consulta o una acción…";
    public override string PaletteMove => "moverse";
    public override string PaletteOther => "abrir en otra pestaña";
    public override string PaletteActions => "solo acciones";
    public override string PaletteObjects => "columnas y más";
    public override string ObjectsOf(string connection) => $"Objetos de {connection}";
    public override string FoundIn(string kind, string table, string schema) => $"{kind} de {table} · {schema}";
    public override string Name(Core.Connections.FoundKind kind) => kind switch
    {
        Core.Connections.FoundKind.Table => TableWord,
        Core.Connections.FoundKind.View => ViewWord,
        Core.Connections.FoundKind.Column => "Columna",
        Core.Connections.FoundKind.PrimaryKey => PrimaryKeyWord,
        Core.Connections.FoundKind.UniqueKey => "Clave única",
        Core.Connections.FoundKind.ForeignKey => ForeignKeyWord,
        Core.Connections.FoundKind.Function => "Función",
        Core.Connections.FoundKind.Aggregate => "Función de agregación",
        Core.Connections.FoundKind.WindowFunction => "Función de ventana",
        Core.Connections.FoundKind.Procedure => "Procedimiento",
        Core.Connections.FoundKind.Trigger => "Disparador",
        Core.Connections.FoundKind.Sequence => "Secuencia",
        Core.Connections.FoundKind.Event => "Evento",
        _ => IndexWord,
    };
    public override string ShortName(Core.Connections.StoredKind kind) => kind switch
    {
        Core.Connections.StoredKind.Aggregate => "agregación",
        Core.Connections.StoredKind.WindowFunction => "ventana",
        _ => Name(Core.Connections.FoundKind.Function + (int)kind),
    };
    public override string Names(Core.Connections.StoredKind kind) => kind switch
    {
        Core.Connections.StoredKind.Procedure => "Procedimientos",
        Core.Connections.StoredKind.Trigger => "Disparadores",
        Core.Connections.StoredKind.Sequence => "Secuencias",
        Core.Connections.StoredKind.Event => "Eventos",
        _ => "Funciones",
    };
    public override string Name(Core.Connections.StoredFactKind kind) => kind switch
    {
        Core.Connections.StoredFactKind.Moment => "Cuándo",
        Core.Connections.StoredFactKind.State => "Estado",
        Core.Connections.StoredFactKind.Scheduler => "Programador del servidor",
        Core.Connections.StoredFactKind.Schedule => "Programación",
        Core.Connections.StoredFactKind.Starts => "Empieza",
        Core.Connections.StoredFactKind.Ends => "Termina",
        Core.Connections.StoredFactKind.LastRun => "Última ejecución",
        Core.Connections.StoredFactKind.Completion => "Al terminar",
        Core.Connections.StoredFactKind.TimeZone => "Zona horaria",
        Core.Connections.StoredFactKind.Arguments => "Argumentos",
        Core.Connections.StoredFactKind.Returns => "Devuelve",
        Core.Connections.StoredFactKind.Language => "Lenguaje",
        Core.Connections.StoredFactKind.Behavior => "Comportamiento",
        Core.Connections.StoredFactKind.DataAccess => "Acceso a datos",
        Core.Connections.StoredFactKind.Security => "Se ejecuta con los permisos de",
        Core.Connections.StoredFactKind.DataType => "Tipo de dato",
        Core.Connections.StoredFactKind.Start => "Primer número",
        Core.Connections.StoredFactKind.Increment => "Incremento",
        Core.Connections.StoredFactKind.Minimum => "Mínimo",
        Core.Connections.StoredFactKind.Maximum => "Máximo",
        Core.Connections.StoredFactKind.Cache => "Números en memoria",
        Core.Connections.StoredFactKind.Cycle => "Vuelve a empezar al final",
        Core.Connections.StoredFactKind.LastValue => "Último número entregado",
        Core.Connections.StoredFactKind.NextValue => "Siguiente número por reservar",
        Core.Connections.StoredFactKind.Column => "Columna",
        Core.Connections.StoredFactKind.Owner => "Propietario",
        Core.Connections.StoredFactKind.Created => "Creación",
        Core.Connections.StoredFactKind.Changed => "Último cambio",
        _ => "Comentario",
    };
    public override string NothingThatIsSeen => "Nada que esta cuenta pueda ver";
    public override string DefinitionHidden => "Sin permiso para ver la definición";
    public override string DefinitionHiddenText => "Existe, pero el servidor no muestra su texto a esta cuenta. Su propietario o un administrador del servidor puede dar ese permiso.";
    public override string StoredMissing(string name) => $"{name} no está";
    public override string StoredMissingText => "Se eliminó o cambió de nombre, o esta cuenta ya no puede verlo.";
    public override string NoPermissionToSee => "Sin permiso para verlo";
    public override string NoneYet => "Todavía no hay";
    public override string CallsFunction => "Llama a la función";
    public override string WriteAName => "Escribe una parte del nombre de una tabla, una columna, un índice, una función, un disparador o cualquier otro objeto.";
    public override string Searching => "Buscando…";
    public override string FoundCount(int count, bool hasMore) => hasMore ? $"Los primeros {Number(count)} resultados. Hay más." : count == 1 ? "1 resultado" : $"{Number(count)} resultados";
    public override string ShowMore => "Mostrar más resultados";
    public override string NoObjectFound(string connection, bool hasAccounts) =>
        hasAccounts ? $"No hay nada con ese nombre en {connection}. La búsqueda solo incluye lo que esta cuenta puede ver, sin los esquemas del sistema." : $"No hay nada con ese nombre en {connection}.";
    public override string Objects => "Objetos";
    public override string QueriesGroup => "Consultas";
    public override string ActionsGroup => "Acciones";
    public override string IsOpen => "Abierta";
    public override string SavedOne => "Guardada";
    public override string TableWord => "Tabla";
    public override string ViewWord => "Vista";
    public override string SearchSql => "Buscar en el SQL…";
    public override string AllConnections => "Todas las conexiones";
    public override string AllStates => "Todos los estados";
    public override string StateDone => "Completada";
    public override string StateFailed => "Error";
    public override string StateCanceled => "Cancelada";
    public override string StateUnknown => "Sin confirmar";
    public override string Hour => "Hora";
    public override string Query => "Consulta";
    public override string State => "Estado";
    public override string Lasted => "Duración";
    public override string RowsWord => "Filas";
    public override string SavedCount(int count) => $"Guardadas · {count}";
    public override string HistoryTitle => "Historial de consultas";
    public override string OnlyHere => "Solo en este equipo";
    public override string HistoryNote(int days) => $"El historial guarda el SQL, no los resultados: las últimas 5.000 consultas, durante {days} días.";
    public override string NoHistoryKept => "El historial está desactivado.";
    public override string ChangeInPrivacy => "Cambiar en Privacidad";
    public override string QueryCount(int count) => count == 1 ? "1 consulta" : $"{Number(count)} consultas";
    public override string FirstRowTime => "Primera fila";
    public override string Total => "Total";
    public override string Open => "Abrir";
    public override string Appearance => "Apariencia";
    public override string EditorAndQueries => "Editor y consultas";
    public override string ShortcutsTitle => "Atajos de teclado";
    public override string Privacy => "Privacidad";
    public override string UpdatesTitle => "Actualizaciones";
    public override string ThemeTitle => "Tema";
    public override string ThemeLight => "Claro";
    public override string ThemeDark => "Oscuro";
    public override string ThemeSystem => "Como el sistema";
    public override string Interface => "Interfaz";
    public override string Language => "Idioma";
    public override string LanguageText => "Cambia la próxima vez que se abra KinSQL. Los mensajes del servidor conservan su idioma.";
    public override string LanguageSystem => "Como el sistema";
    public override string InterfaceSize => "Tamaño de la interfaz";
    public override string InterfaceSizeText => "Menús, árbol y tablas. El editor tiene su propio tamaño.";
    public override string TableDensity => "Densidad de las tablas";
    public override string DensityCompact => "Compacta";
    public override string DensityNormal => "Normal";
    public override string DensityWide => "Amplia";
    public override string ReduceMotion => "Reducir animaciones";
    public override string DataTitle => "Datos";
    public override string NumberFormatTitle => "Formato de los números";
    public override string NumberFormatText => "Solo cambia cómo se ven. Lo que se copia, edita o exporta es el valor del servidor.";
    public override string AsServer => "Como los da el servidor";
    public override string ShowNullAs => "Mostrar NULL como";
    public override string EditorTitle => "Editor";
    public override string FontTitle => "Tipografía";
    public override string SizeAndIndent => "Tamaño y sangría";
    public override string TextSize => "Tamaño del texto";
    public override string Indentation => "Sangría";
    public override string Spaces(int count) => $"{count} espacios";
    public override string KeywordsWhenFormatting => "Palabras clave al formatear";
    public override string UpperCase => "MAYÚSCULAS";
    public override string LowerCase => "minúsculas";
    public override string AsWritten => "Sin cambios";
    public override string SuggestWhileWriting => "Autocompletar mientras escribes";
    public override string SuggestWhileWritingText => "Con las tablas y columnas de la conexión. Siempre disponible con Ctrl Espacio.";
    public override string RunningTitle => "Ejecución";
    public override string TimeLimit => "Tiempo máximo por consulta";
    public override string TimeLimitText => "Al cumplirse, se le pide al servidor que se detenga.";
    public override string NoLimit => "Sin límite";
    public override string LimitReached(TimeSpan limit) => $"La consulta se detuvo porque llegó al límite de {Duration(limit)} de las preferencias.";
    public override string WarnOfWhole => "Avisar antes de UPDATE o DELETE sin WHERE";
    public override string WarnOfWholeText => "En una conexión de producción siempre se pregunta por todo lo que escribe.";
    public override string SaveEach => "Confirmación automática";
    public override string SaveEachText => "Si se desactiva, lo que se escribe espera en una transacción hasta COMMIT o ROLLBACK.";
    public override string SearchAction => "Buscar acción o tecla…";
    public override string Reset => "Restablecer";
    public override string PressKeys => "Pulsa la combinación…";
    public override string ChangeShortcut(string action) => $"Cambiar el atajo de {action}";
    public override string NeedsControl => "Necesita Ctrl o Alt";
    public override string UsedBy(string action) => $"Ya la usa {action}";
    public override string PrivacyText => "Las conexiones van directamente de este equipo al servidor. KinSQL no envía informes ni estadísticas.";
    public override string LookForUpdates => "Buscar actualizaciones";
    public override string LookForUpdatesText => "Una vez al día, en GitHub. Es lo único que KinSQL consultaría por su cuenta.";
    public override string InThisComputer => "En este equipo";
    public override string Passwords => "Contraseñas";
    public override string PasswordsText => "En el almacén seguro del sistema, nunca en un archivo de KinSQL.";
    public override string StoreAvailable => "Almacén disponible";
    public override string StoreMissing => "No hay almacén";
    public override string HistoryText => "El SQL ejecutado, que puede contener datos personales.";
    public override string DoNotKeep => "No guardar";
    public override string Days(int count) => $"{count} días";
    public override string KeepTabs => "Recuperar las pestañas abiertas";
    public override string KeepTabsText => "Su texto se guarda en este equipo, aunque no se haya ejecutado. No se ejecuta nada al volver a abrirlas.";
    public override string LocalData => "Datos locales";
    public override string OpenFolder => "Abrir carpeta";
    public override string DeleteEverything => "Borrar todo…";
    public override string DeleteEverythingTitle => "Borrar los datos locales";
    public override string DeleteEverythingText => "Se borrarán de este equipo las conexiones, sus contraseñas, el historial, las consultas guardadas y los fragmentos. Las consultas abiertas en pestañas se quedan. En los servidores no cambia nada. No se puede deshacer.";
    public override string DeleteEverythingAction => "Borrar todo";
    public override string NeverChecked => "Nunca";
    public override string Channel => "Canal";
    public override string ChannelStable => "Versiones listas para el uso diario.";
    public override string ChannelPreview => "Lo que viene, antes de estar terminado.";
    public override string DownloadInBackground => "Descargar en segundo plano";
    public override string DownloadInBackgroundText => "Solo si busca actualizaciones por su cuenta. Se instala cuando se reinicia desde aquí.";
    public override string LastCheck => "Última comprobación";
    public override string LookNow => "Buscar ahora";
    public override string UpdateShort(string version) => $"KinSQL {version} disponible";
    public override string SeeInGitHub => "Explorar en GitHub";
    public override string ReportProblem => "Informar de un problema";
    public override string InstalledWord => "Instalado";
    public override string VersionWord => "Versión";
    public override string SystemWord => "Sistema";
    public override string Diagnosis => "Información de diagnóstico";
    public override string DiagnosisText => "Versiones de KinSQL y del sistema. Nada de las conexiones.";

    protected override string[] Months { get; } = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];
    public override string Name(Shell.ActionGroup group) => group switch { Shell.ActionGroup.Queries => "Consultas", Shell.ActionGroup.Navigation => "Navegación", _ => "Tablas" };

    public override string ReviewCount(int count) => count == 1 ? "Revisar 1 cambio" : $"Revisar {Number(count)} cambios";
    public override string QueryDone(TimeSpan elapsed) => $"Consulta completada · {Duration(elapsed)}";

    public override string Development => "Local";
    public override string Yesterday => "Ayer";
    public override string Now => "Ahora";
    public override string All => "Todas";
    public override string General => "General";
    public override string File => "Archivo";
    public override string No => "No";
    public override string Optional => "Opcional";
    public override string Duplicate => "Duplicar";
    public override string EditShort => "Editar";
    public override string CopyOf(string name) => $"{name} (copia)";
    public override string NothingFound => "Sin coincidencias";
    public override string SeeConnections => "Ver todas las conexiones";
    public override string SavedHere => "Guardadas en este equipo";
    public override string SavedConnections(int count) => count == 1 ? "1 conexión guardada" : $"{Number(count)} conexiones guardadas";
    public override string SearchConnections => "Buscar por nombre, servidor o base…";
    public override string LastUsed => "Último uso";
    public override string NotConnected => "no conectada";
    public override string InStore => "Guardada";
    public override string AskedEachTime => "Se pide";
    public override string Protection => "Protección";
    public override string ProtectionText => "Con solo lectura, el servidor rechaza los cambios. Es una ayuda contra descuidos, no sustituye los permisos del usuario.";
    public override string ProductionConfirms => "En producción siempre se confirma cada cambio.";
    public override string ConfirmsWrites => "Confirmar escrituras";
    public override string DeleteConnectionLabel => "Eliminar conexión…";
    public override string NewConnectionText => "Conecta KinSQL a una base de datos.";
    public override string TestConnection => "Probar conexión";
    public override string OnlySave => "Solo guardar";
    public override string SaveAndConnect => "Guardar y conectar";
    public override string ItConnects => "Conexión correcta";
    public override string DatabaseFileHelp => "SQLite. El archivo tiene que existir.";
    public override string ShowPassword => "Mostrar lo escrito";
    public override string SavedSecret => "Guardada, no se muestra";
    public override string OnlyIfItHasOne => "Solo si la clave tiene una";
    public override string EncryptionLabel => "Modo SSL";
    public override string EncryptionVerified => "Verificar certificado y nombre (verify-full)";
    public override string EncryptionAuthority => "Verificar certificado (verify-ca)";
    public override string EncryptionRequired => "Cifrar sin verificar (require)";
    public override string EncryptionPreferred => "Cifrar si se puede (prefer)";
    public override string EncryptionVerifiedHelp => "Cifra la conexión y comprueba que el certificado pertenece a este servidor.";
    public override string EncryptionAuthorityHelp => "Cifra y comprueba quién emitió el certificado, pero no el nombre del servidor.";
    public override string EncryptionRequiredHelp => "Cifra, pero no comprueba quién responde. Alguien en la red podría hacerse pasar por el servidor.";
    public override string EncryptionPreferredHelp => "Si el servidor no cifra, todo viaja en claro, también los datos. Solo para un servidor en este equipo.";
    public override string EncryptionModes => "Qué comprueba cada modo";
    public override string EncryptionModesText => "require cifra, pero no verifica el servidor. verify-ca valida la autoridad. verify-full valida también el nombre.";
    public override string AuthorityFile => "Certificado de la autoridad (CA)";
    public override string AuthorityOfSystem => "Las autoridades de confianza del sistema";
    public override string CertificateFile => "Certificado de cliente";
    public override string CertificateKeyFile => "Clave privada";
    public override string UseSsh => "Conectar a través de un túnel SSH";
    public override string UseSshText => "El servidor de la base se resuelve desde la máquina SSH.";
    public override string UseJump => "Pasar antes por otro servidor SSH";
    public override string SshHost => "Servidor SSH";
    public override string SshUser => "Usuario SSH";
    public override string SshKey => "Clave privada";
    public override string SshKeyFile => "Archivo de clave";
    public override string Passphrase => "Frase de la clave";
    public override string FirstTimeOf(string server) => $"Primera conexión con {server}";
    public override string CompareFingerprint => "Compárala con la huella que dé quien administra el servidor.";
    public override string DidNotConnect => "No se pudo abrir la conexión";
    public override string LoginRefused(string user) => $"El servidor rechazó la contraseña de {user}";
    public override string LoginRefusedAdvice => "El servidor responde. Revisa el usuario y la contraseña, o desde qué equipos admite el servidor a ese usuario.";
    public override string NoDatabase(string name) => $"No existe la base de datos {name}";
    public override string NoDatabaseAdvice => "El servidor responde y acepta el usuario. Revisa el nombre de la base de datos.";
    public override string DatabaseDenied(string user) => $"{user} no tiene acceso a esta base de datos";
    public override string DatabaseDeniedAdvice => "El servidor acepta el usuario. El permiso lo da quien administra el servidor.";
    public override string CertificateRefused => "No se pudo verificar el certificado del servidor";
    public override string CertificateRefusedAdvice => "Elige el certificado de su autoridad. Sin él no se sabe quién responde.";
    public override string NoEncryption => "El servidor no ofrece cifrado";
    public override string NoEncryptionAdvice => "Si el servidor está en este equipo, «Cifrar si se puede» conecta. A través de una red, activa SSL en el servidor o usa un túnel SSH.";
    public override string NoAnswer(string server) => $"No hay respuesta de {server}";
    public override string NoAnswerAdvice => "Revisa el servidor y el puerto, que esté en marcha y que ningún cortafuegos lo impida.";
    public override string HostChangedTitle => "La clave del servidor SSH cambió";
    public override string HostChangedAdvice => "Podría haber alguien en medio. Si el servidor se reinstaló, olvida su clave en el menú de la conexión.";
    public override string TunnelRefused => "El servidor SSH rechazó el acceso";
    public override string TunnelRefusedAdvice => "El servidor responde. Revisa el usuario, y la clave o la contraseña.";
    public override string TunnelFailed => "No se pudo abrir el túnel SSH";
    public override string ImportConnections => "Importar…";
    public override string ImportedText(int count, int skipped) => $"{SavedConnectionsFound(count)}{(skipped > 0 ? $" Otras {Number(skipped)} son de bases de datos que KinSQL todavía no usa." : "")}";
    public override string SavedConnectionsFound(int count) => count == 1 ? "1 conexión en el archivo." : $"{Number(count)} conexiones en el archivo.";
    public override string ImportedNote => "No se leen contraseñas. Las que no indican su entorno quedan como Producción, que confirma cada cambio.";
    public override string NotAConnectionFile => "El archivo no tiene conexiones que se entiendan. Se pueden leer: data-sources.json de DBeaver, los servidores exportados por pgAdmin, connections.xml de MySQL Workbench y pg_service.conf.";

    public override string ImportConnectionsLong => "Importar conexiones…";

    public override string Comma => "Coma ( , )";
    public override string Semicolon => "Punto y coma ( ; )";
    public override string ExportResults => "Exportar resultados";
    public override string NameAndColumns(string name, int columns) => $"{name} · {(columns == 1 ? "1 columna" : $"{Number(columns)} columnas")}";
    public override string WithMark => "UTF-8 con BOM, para Excel";
    public override string Decimals => "Decimales";
    public override string PointDecimals => "Punto: 128.50";
    public override string CommaDecimals => "Coma: 128,50";
    public override string NullValues => "Valores NULL";
    public override string EmptyCell => "Celda vacía";
    public override string WithColumnNames => "Incluir nombres de columna";
    public override string ExcelHelp => "Los números y las fechas se escriben como tales. Lo que Excel redondearía, como un número de más de 15 cifras, se escribe como texto.";
    public override string TargetTable => "Tabla de las sentencias INSERT";
    public override string TargetTableHelp => "Es solo un nombre en el archivo. No se escribe nada en la base de datos.";
    public override string Preview => "Vista previa";
    public override string Copied => "Copiado";
    public override string LoadedRows => "Filas cargadas";
    public override string LoadedRowsText(long rows) => rows == 1 ? "1 fila, tal como se ve" : $"{Number(rows)} filas, tal como se ven";
    public override string LoadedPart(long rows) => $"{Number(rows)} filas. El resultado no está completo.";
    public override string RunAgain => "Volver a ejecutar";
    public override string RunAgainText => "Con los datos de ahora, directo al archivo";
    public override string CannotRunAgain => "La sentencia cambia datos, así que no se repite";
    public override string ExportWithoutEdits => "Los cambios sin guardar no se exportan.";
    public override string ExportRows(long rows) => rows == 1 ? "Exportar 1 fila…" : $"Exportar {Number(rows)} filas…";
    public override string ExportAll => "Exportar…";
    public override string ImportCsvInto(string table) => $"Importar CSV en {table}";
    public override string YearFirst => "AAAA-MM-DD";
    public override string DayFirst => "DD/MM/AAAA";
    public override string MonthFirst => "MM/DD/AAAA";
    public override string Dates => "Fechas";
    public override string Columns => "Columnas";
    public override string Review => "Revisión";
    public override string Result => "Resultado";
    public override string Example => "Ejemplo";
    public override string ColumnOfTheFile => "Columna del CSV";
    public override string ColumnOf(string table) => $"Columna de {table}";
    public override string DoNotImport => "No importar";
    public override string IsLeftOut => "Se omite";
    public override string StepBack => "Atrás";
    public override string Checking => "revisando…";
    public override string CheckingRows(long rows) => $"revisando, {Number(rows)} filas…";
    public override string Rows(long rows) => rows == 1 ? "1 fila" : $"{Number(rows)} filas";
    public override string RightRows(long rows) => rows == 1 ? "1 correcta" : $"{Number(rows)} correctas";
    public override string WrongRows(long rows) => rows == 1 ? "1 fila no válida" : $"{Number(rows)} filas no válidas";
    public override string ReviewRows(long rows) => rows == 1 ? "Revisar 1 fila" : $"Revisar {Number(rows)} filas";
    public override string ImportRows(long rows) => rows == 1 ? "Importar 1 fila" : $"Importar {Number(rows)} filas";
    public override string GivenByTheDatabase => "La pone la base de datos";
    public override string UsesDefault(string value) => $"Usa {value}";
    public override string NeedsAValue => "Obligatoria, y sin valor";
    public override string StaysNull => "Queda en NULL";
    public override string FileNotUnderstood => "No se pudo leer el archivo";
    public override string AreLeftOut => "Se omiten, y quedan en otro archivo.";
    public override string LeftOutInAFile => "Las filas que se omiten se escriben, con el motivo, en un archivo .rejected.csv junto al original.";
    public override string RowsOfOtherLength(long rows, int columns) => $"{Rows(rows)} sin {Number(columns)} valores";
    public override string LinesAndExample(System.Collections.Generic.IReadOnlyList<long> lines, string example) => $"{(lines.Count == 1 ? "Línea" : "Líneas")} {string.Join(", ", lines.Select(Number))}{(example.Length > 0 ? $", por ejemplo {example}" : "")}.";
    public override string RowsWithProblem(long rows, string column, KinSQL.Core.Transfer.CsvProblem problem) => $"{Rows(rows)}, columna {column}: {Problem(problem)}";
    public override string Problem(KinSQL.Core.Transfer.CsvProblem problem) => problem switch { KinSQL.Core.Transfer.CsvProblem.NotANumber => "no es un número", KinSQL.Core.Transfer.CsvProblem.NotAnInteger => "tiene decimales y la columna no los admite", KinSQL.Core.Transfer.CsvProblem.NotADate => "la fecha no existe o está escrita de otra forma", KinSQL.Core.Transfer.CsvProblem.TooLong => "es más largo de lo que admite la columna", KinSQL.Core.Transfer.CsvProblem.Missing => "la columna necesita un valor", KinSQL.Core.Transfer.CsvProblem.OutOfRange => "está fuera de los límites de la columna", KinSQL.Core.Transfer.CsvProblem.NotInEncoding => "tiene letras que la codificación de la columna no admite", KinSQL.Core.Transfer.CsvProblem.NotAChoice => "no es uno de los valores que admite la columna", _ => "la fila tiene otra cantidad de valores" };
    public override string DatesNotSure => "Las fechas se pueden leer de dos formas";
    public override string DatesNotSureText => "Ninguna de las primeras filas aclara si va antes el día o el mes. Comprueba el orden elegido arriba.";
    public override string RowsToInsert => "Filas que se insertan";
    public override string RowsLeftOut => "Se omiten";
    public override string Destination => "Destino";
    public override string HowItIsWritten => "Cómo se escriben";
    public override string IsProduction => "Es una base de datos de producción";
    public override string IsProductionImport(string connection) => $"Las filas se insertan en {connection}.";
    public override string IfSomethingFails => "Si el servidor no admite una fila";
    public override string ToInsert => "insertar";
    public override string ToClose => "cerrar";
    public override KinSQL.Core.Transfer.DateOrder UsualDates => KinSQL.Core.Transfer.DateOrder.DayFirst;

    // Transfers
    public override string CheckTransfer => "Comprobar una transferencia…";
    public override string TransferTitle => "Comprobar una transferencia";
    public override string TransferOnlyChecks => "Solo comprueba. Esta versión no escribe ninguna fila.";
    public override string TransferEnds => "Origen y destino";
    public override string TransferCheckStep => "Comprobación";
    public override string TransferSource => "Origen";
    public override string TransferAccount => "Cuenta";
    public override string TransferChooseTable => "Elige la tabla de destino.";
    public override string TransferOpenOnes => "Aparecen las conexiones abiertas del mismo motor. MySQL y MariaDB cuentan como dos.";
    public override string TransferReading => "Leyendo el destino…";
    public override string TransferNotPossible => "No puede ser el destino";
    public override string TransferReadOnly(string connection) => $"{connection} es de solo lectura. Para elegirla como destino, primero hay que permitir los cambios en ella.";
    public override string TransferSameTable => "Es la misma tabla que el origen, aunque la conexión tenga otro nombre.";
    public override string TransferReadsTarget => "La consulta también lee la tabla de destino";
    public override string TransferReadsTargetText => "Lo que se inserta podría cambiar lo que la consulta lee.";
    public override string TransferToProduction(string connection) => $"El destino, {connection}, es una base de datos de producción";
    public override string TransferToProductionText => "Comprueba que es la que quieres. Las lecturas de la comprobación también le dan trabajo al servidor.";
    public override string TransferAccept(string loss) => $"Aceptar: {loss}";
    public override string TransferFits => "Encaja";
    public override string TransferCannotConvert => "Los tipos no se pueden convertir";
    public override string TransferMayFail(string reasons) => $"Puede fallar: {reasons}";
    public override string TransferColumnCannotConvert(string column) => $"Los valores no se pueden convertir al tipo de {column}. Elige otra columna o déjala fuera.";
    public override string TransferLossNotAccepted(string column) => $"{column} puede perder datos. Acéptalo en su fila o déjala fuera.";
    public override string TransferColumnIsClosed(string column) => $"{column} no admite valores: los pone la base de datos, o la cuenta no tiene permiso.";
    public override string TransferLeaveOut => "Dejar fuera";
    public override string TransferAboutTarget => "Lo que tiene el destino";
    public override string TransferUniqueKeys(string keys) => $"Claves únicas: {keys}";
    public override string TransferForeignKeys(string keys) => $"Claves foráneas: {keys}";
    public override string TransferRules(string rules) => $"Otras restricciones: {rules}";
    public override string TransferTriggers(string triggers) => $"Disparadores que se ejecutarían: {triggers}";
    public override string TransferNoTriggers => "Disparadores: no se ve ninguno con esta cuenta";
    public override string TransferCounterStays(string column) => $"El contador de {column} no avanza con los números que se insertan, así que el siguiente podría repetirse.";
    public override string TransferRowPolicies => "La tabla tiene reglas por fila, que pueden rechazar algunas.";
    public override string TransferMost => "Filas que se pueden omitir antes de detenerse";
    public override string TransferMostIsWrong => "Escribe cuántas filas se pueden omitir, desde 0.";
    public override string TransferRunCheck => "Comprobar sin escribir";
    public override string TransferRunAgain => "Comprobar otra vez";
    public override string TransferChecking(long rows, long keys) => keys > 0 ? $"{Number(rows)} filas leídas, {Number(keys)} claves buscadas en el destino…" : $"{Number(rows)} filas leídas…";
    public override string TransferRowsRead => "Filas leídas";
    public override string TransferWrongValues => "Con valores no válidos";
    public override string TransferRepeated => "Con clave repetida";
    public override string TransferExisting => "Claves que ya existen";
    public override string TransferPartial => "Comprobación parcial";
    public override string TransferPartialText(long rows, string reason) => $"Solo se leyeron {Number(rows)} filas del origen. {reason} De las demás no se sabe nada.";
    public override string TransferWasStopped => "Se detuvo.";
    public override string TransferWouldFail(long rows) => rows == 1 ? "Al menos 1 fila fallaría" : $"Al menos {Number(rows)} filas fallarían";
    public override string TransferNothingFound => "No se encontró ningún problema en lo que se comprobó";
    public override string TransferAllRead(long rows) => $"Se leyeron todas las filas del origen: {Number(rows)}.";
    public override string TransferUndoesAll(long row) => row > 0 ? $"Con todo o nada, se detendría en la fila {Number(row)} o antes, y se desharía todo: no quedaría ninguna fila." : "Con todo o nada, se detendría en la primera fila que fallara y se desharía todo: no quedaría ninguna fila.";
    public override string TransferGoesOverMost(long most) => $"Son más de las {Number(most)} que se pueden omitir: se detendría, y las filas guardadas hasta entonces se quedarían.";
    public override string TransferLeavesOut(long most) => $"Las filas que fallaran se omitirían y las demás se guardarían por partes. Con más de {Number(most)}, se detendría, y lo ya guardado se quedaría.";
    public override string TransferRowsAndExample(System.Collections.Generic.IReadOnlyList<long> rows, string example) => $"{(rows.Count == 1 ? "Fila" : "Filas")} {string.Join(", ", rows.Select(Number))}{(example.Length > 0 ? $". Por ejemplo: {example}" : "")}";
    public override string TransferChanged(string column, long values) => $"{column}: {(values == 1 ? "1 valor cambiaría" : $"{Number(values)} valores cambiarían")}, como se aceptó";
    public override string TransferExampleOnly(string example) => $"Por ejemplo: {example}";
    public override string TransferRepeatedKey(string key, long rows) => $"{key}: {(rows == 1 ? "1 fila repite" : $"{Number(rows)} filas repiten")} la clave de otra anterior del origen";
    public override string TransferExistingKey(string key, long rows) => $"{key}: {(rows == 1 ? "1 clave ya existe" : $"{Number(rows)} claves ya existen")} en el destino";
    public override string TransferUnknown => "Lo que no se sabe sin escribir";
    public override string TransferUnknownText => "Si se cumplen las claves foráneas y las demás restricciones, qué harían los disparadores, si el servidor admite cada fila y qué cambian otros mientras tanto.";
    public override string TransferKeyNotWhole(string key) => $"{key}: no se buscaron claves, porque el origen no da todas sus columnas.";
    public override string TransferKeyNotCompared(string key) => $"{key}: no se buscó si sus claves ya existen en el destino.";
    public override string TransferKeyNotFound(string key, string error) => $"{key}: no se pudo buscar en el destino. {error}";
    public override string TransferKeysCompared(string key, long keys) => $"{key}: en el destino solo se buscaron las primeras {Number(keys)} claves.";
    public override string TransferKeyIsLoose(string key) => $"{key}: el destino puede tomar como iguales textos que solo cambian en mayúsculas, acentos o espacios. Entre las filas del origen solo se cuentan los idénticos.";
    public override string TransferKeyChanges(string key) => $"{key}: pierde datos al convertirse, así que dos claves distintas podrían acabar iguales.";
    public override string TransferColumnsNotChecked(string columns) => $"Columnas con valores que KinSQL no puede comprobar: {columns}.";
    public override string TransferOnlyReads => "La consulta cambia datos, así que no puede ser el origen.";
    public override string TransferSkipsWrong => "Omitir las filas que fallan, hasta un límite, y guardar las demás";
    public override string TransferRepeatedNotLooked(string key) => $"{key}: no se buscaron claves repetidas entre las filas del origen.";
    public override string TransferExistingFail => "Una fila cuya clave ya existe en el destino falla. Ninguna se actualiza.";
    public override string TransferIndexNotChecked(string index) => $"{index}: KinSQL no comprueba este índice único.";
    public override string TransferReason(FitReason reason) => reason switch
    {
        FitReason.Nulls => "hay valores vacíos (NULL)",
        FitReason.Range => "números o fechas fuera de rango",
        FitReason.Length => "textos demasiado largos",
        FitReason.Encoding => "letras que la codificación no tiene",
        FitReason.Choice => "valores que no están en la lista",
        FitReason.Format => "valores de otro tipo o con otro formato",
        FitReason.ZeroDates => "fechas con ceros",
        FitReason.Unknown => "solo lo sabe el servidor",
        FitReason.Decimals => "se redondean los decimales",
        FitReason.Precision => "se pierden las últimas cifras",
        FitReason.Time => "se pierde la hora",
        FitReason.Fraction => "se pierden fracciones de segundo",
        FitReason.Zone => "cambia la zona horaria",
        FitReason.Padding => "no se conservan los espacios o ceros finales",
        FitReason.Writing => "se escribe de otra forma, como 007 y 7",
        _ => "el servidor lo convierte a su manera",
    };
    public override string TransferProblem(TargetProblem problem) => problem switch
    {
        TargetProblem.View => "Es una vista, y las filas van a una tabla.",
        TargetProblem.NotATable => "No es una tabla normal: sus filas están en otro lugar o no se guardan.",
        TargetProblem.ReadOnlyServer => "El servidor, o su archivo, no admite cambios.",
        TargetProblem.ReadOnlyAccount => "En esta base de datos, las sesiones de la cuenta son de solo lectura.",
        _ => "La cuenta no tiene permiso para insertar en esta tabla.",
    };

    public override string ContinueEditing => "Seguir editando";
    public override string OpenInEditor => "Abrir en el editor";
    public override string ApplyChanges(int count) => count == 1 ? "Aplicar 1 cambio" : $"Aplicar {Number(count)} cambios";
    public override string AppliedTogether => "Se aplican juntos: si uno falla, no se guarda ninguno.";
    public override string AppliedOneByOne => "El servidor guarda cada uno al momento: si uno falla, los anteriores se quedan.";
    public override string AppliedInTransaction => "Quedan en la transacción abierta hasta que se guarde.";
    public override string OthersChanges => "Comprobación de cambios ajenos";
    public override string OthersChangesText => "Antes de cada cambio se compara la fila con la que se leyó. Si otra persona la cambió, se deshace todo.";
    public override string IsProductionTitle(string name) => $"{name} es una base de producción";
    public override string IsProductionText => "Quien la esté usando verá los cambios al momento.";
    public override string Automatic => "automático";
    public override string EditsSummary(int added, int changed, int deleted) => string.Join(" · ", new[] { added > 0 ? added == 1 ? "1 nueva" : $"{Number(added)} nuevas" : "", changed > 0 ? changed == 1 ? "1 editada" : $"{Number(changed)} editadas" : "", deleted > 0 ? deleted == 1 ? "1 eliminada" : $"{Number(deleted)} eliminadas" : "" }.Where(part => part.Length > 0));

    public override string ApplyingChanges => "Aplicando los cambios…";
    public override string ChangesApplied(TimeSpan elapsed) => $"Cambios guardados · {Duration(elapsed)}";
    public override string ChangeFailed(string error, int number, int saved, int all) => $"{(saved == 0 ? "No se guardó nada." : $"Se guardaron {Number(saved)} de {Number(all)} sentencias. Falló la {Number(number)}.")} {error}";
    public override string NotConnectedYet => "La conexión no está abierta.";
    public override string WrongFilter => "El valor de un filtro no es válido para su columna.";
    public override string DiscardStructureQuestion(string name) => $"Los cambios de {name} no están guardados y se perderán.";

    public override string Row => "Fila";
    public override string ImportShort => "Importar…";
    public override string AddFilter => "Añadir filtro";
    public override string ApplyFilter => "Filtrar";
    public override string RemoveFilter(string text) => $"Quitar el filtro {text}";
    public override string PreviousRows => "Filas anteriores";
    public override string NextRows => "Filas siguientes";
    public override string SortBy(string column) => $"Ordenar por {column}";
    public override string EmptyTable => "La tabla no tiene filas";
    public override string EmptyTableText => "Aquí se pueden añadir filas, o importarlas de un CSV.";
    public override string Loading => "Cargando…";
    public override string Value => "Valor";
    public override string Condition => "Condición";
    public override string ColumnLabel => "Columna";
    public override string TableRange(long first, long last, long? all, bool isGuess) => $"{Number(first)}-{Number(last)}{(all is { } count ? $" de {Number(count)}{(isGuess ? " est." : "")}" : "")}";
    public override string Name(Core.Editing.FilterKind kind) => kind switch { Core.Editing.FilterKind.Equal => "es igual a", Core.Editing.FilterKind.NotEqual => "es distinto de", Core.Editing.FilterKind.Greater => "es mayor que", Core.Editing.FilterKind.GreaterOrEqual => "es al menos", Core.Editing.FilterKind.Less => "es menor que", Core.Editing.FilterKind.LessOrEqual => "es como mucho", Core.Editing.FilterKind.Contains => "contiene", Core.Editing.FilterKind.StartsWith => "empieza por", Core.Editing.FilterKind.OneOf => "es uno de", Core.Editing.FilterKind.IsNull => "es NULL", _ => "no es NULL" };

    public override string Yes => "Sí";
    public override string TryAgain => "Reintentar";
    public override string NameLabel => "Nombre";
    public override string Type => "Tipo";
    public override string Comment => "Comentario";
    public override string Default => "Predeterminado";
    public override string DefaultLabel => "Valor predeterminado";
    public override string Nullable => "Nulo";
    public override string Method => "Método";
    public override string Definition => "Definición";
    public override string Indexes => "Índices";
    public override string Constraints => "Claves y restricciones";
    public override string SizeLabel => "Tamaño";
    public override string Reads => "Lecturas";
    public override string Key => "Clave";
    public override string PartsOf(string name) => $"Partes de {name}";
    public override string CouldNotRead(string name) => $"No se pudo leer {name}";
    public override string AddColumn => "Añadir columna";
    public override string NewColumn => "Columna nueva";
    public override string RemoveColumn => "Quitar columna";
    public override string ColumnTitle(string name) => $"Columna {name}";
    public override string ColumnCount(int count) => count == 1 ? "1 columna" : $"{Number(count)} columnas";
    public override string AllowsNull => "Permite NULL";
    public override string CommentOfTable => "Comentario de la tabla";
    public override string NothingPending => "Sin cambios pendientes";
    public override string KeepColumn => "Conservar columna";
    public override string DropColumn => "Eliminar columna";
    public override string UsedByTitle => "La usan";
    public override string UsualTypes => "Tipos habituales";
    public override string OnlyRenames(string engine) => $"{engine} solo permite renombrar o eliminar una columna que ya existe. Para lo demás hay que recrear la tabla.";
    public override string OnlyWhenCreated(string engine) => $"{engine} solo admite restricciones al crear la tabla.";
    public override string NewIndex => "Nuevo índice";
    public override string CreateIndexAction => "Crear índice";
    public override string DropIndex => "Eliminar índice…";
    public override string DropIndexAction => "Eliminar índice";
    public override string DropIndexTitle(string name) => $"Eliminar el índice {name}";
    public override string NewConstraint => "Nueva restricción";
    public override string CreateConstraintAction => "Crear restricción";
    public override string DropConstraint => "Eliminar restricción…";
    public override string DropConstraintAction => "Eliminar restricción";
    public override string DropConstraintTitle(string name) => $"Eliminar la restricción {name}";
    public override string IndexCount(int count) => count == 1 ? "1 índice" : $"{Number(count)} índices";
    public override string ConstraintCount(int count) => count == 1 ? "1 restricción validada" : $"{Number(count)} restricciones validadas";
    public override string ConstraintsNotValid(int all, int wrong) => $"{Number(all)} restricciones · {Number(wrong)} sin validar";
    public override string NotValidated => "Sin validar";
    public override string NoIndexes => "La tabla no tiene índices";
    public override string NoConstraints => "La tabla no tiene claves ni restricciones";
    public override string NoReads => "Sin lecturas";
    public override string InvalidIndex => "No válido";
    public override string ReadsNote(string since) => $"Lecturas contadas por el servidor{(since.Length > 0 ? $" desde {since}" : "")}. Antes de borrar un índice sin lecturas, compruébalo también en las réplicas.";
    public override string MoreAbout(string name) => $"Más sobre {name}";
    public override string Descending => "Descendente";
    public override string ReferencedColumn => "Columna referenciada";
    public override string ReferencedTable => "Referencia";
    public override string OnUpdate => "Al actualizar";
    public override string OnDelete => "Al eliminar";
    public override string UniqueIndex => "No permitir valores repetidos";
    public override string WithoutLocking => "Crear sin bloquear las escrituras";
    public override string WithoutLockingHelp => "CONCURRENTLY. Tarda más. Si falla, deja un índice no válido que hay que eliminar.";
    public override string AlsoIndex => "Crear también un índice";
    public override string ForeignNotIndexed(string engine) => $"{engine} no indexa las claves foráneas";
    public override string ForeignNotIndexedText => "Sin el índice, borrar una fila de la otra tabla obliga a recorrer esta entera.";
    public override string ConditionHelp => "SQL que tiene que cumplir cada fila.";
    public override string DropTable => "Eliminar tabla…";
    public override string DropView => "Eliminar vista…";
    public override string DropTableAction => "Eliminar tabla";
    public override string DropViewAction => "Eliminar vista";
    public override string DropTableTitle(string name) => $"Eliminar la tabla {name}";
    public override string DropViewTitle(string name) => $"Eliminar la vista {name}";
    public override string DropViewText => "Solo se pierde la consulta. Las filas están en sus tablas.";
    public override string DropTableText(long? rows, int indexes) => rows is { } count ? $"Se borran la tabla, sus {Number(count)} filas estimadas y sus índices ({Number(indexes)}). No se puede deshacer." : $"Se borran la tabla, todas sus filas y sus índices ({Number(indexes)}). No se puede deshacer.";
    public override string DropTableAndViews(int count) => count == 1 ? "Eliminar tabla y vista" : $"Eliminar tabla y {Number(count)} vistas";
    public override string ViewsDepend(int count, bool isView) => $"{(count == 1 ? "Una vista depende" : $"{Number(count)} vistas dependen")} de esta {(isView ? "vista" : "tabla")}";
    public override string TablesReference(int count) => count == 1 ? "Una tabla tiene una clave foránea hacia esta" : $"{Number(count)} tablas tienen claves foráneas hacia esta";
    public override string StopIfUsed => "Detenerse si hay dependencias";
    public override string StopIfUsedText(string engine) => $"RESTRICT. {engine} rechazará la eliminación.";
    public override string DropDependents(int count) => count == 1 ? "Eliminar también la vista" : $"Eliminar también las {Number(count)} vistas";
    public override string DropDependentsText(string names, bool andKeys) => $"CASCADE. Borra {names}{(andKeys ? ", y las claves foráneas hacia esta tabla" : "")}, y lo que dependa de ello.";
    public override string DropReferences => "Eliminar también las claves foráneas";
    public override string DropReferencesText => "CASCADE. Las otras tablas y sus filas se quedan, sin esa comprobación.";
    public override string ViewsWillFail => "Las vistas no se borran, pero dejan de funcionar hasta que la tabla vuelva a existir.";
    public override string WriteToConfirm(string name) => $"Escribe {name} para confirmar";
    public override string OnlyToRead => "Solo lectura. Según el catálogo de la base de datos.";
    public override string LineCount(int count) => count == 1 ? "1 línea" : $"{Number(count)} líneas";
    public override string SaveView => "Guardar vista";
    public override string SaveViewTitle(string name) => $"Guardar la vista {name}";
    public override string ViewLoaded => "Vista cargada";
    public override string ViewKeepsColumns => "Guardar conserva las columnas";
    public override string ViewKeepsColumnsText => "CREATE OR REPLACE solo permite añadir columnas al final. Para quitarlas o cambiar su tipo hay que recrear la vista.";
    public override string ViewIsMadeAgain => "Guardar la vuelve a crear";
    public override string ViewIsMadeAgainText => "SQLite no puede reemplazar una vista. Se borra y se crea en un solo paso: si algo falla, queda como estaba.";
    public override string MaterializedTitle => "Guarda sus propias filas";
    public override string MaterializedText => "Una vista materializada no se puede reemplazar. Hay que eliminarla y volver a crearla.";
    public override string OnlyOneView => "El texto tiene que ser una sola sentencia CREATE VIEW.";
    public override string DependsOn => "Depende de";
    public override string FirstRows(long count) => $"Primeras {Number(count)} filas";
    public override string Permissions => "Permisos";
    public override string Who => "Quién";
    public override string Where => "Dónde";
    public override string CanGrant => "Puede concederlos";
    public override string NoGrants => "No hay permisos que mostrar";
    public override string NoGrantsText => "Solo puede usarla su propietario, o este usuario no puede ver los permisos de otros.";
    public override string NewTable => "Nueva tabla";
    public override string NewTableLabel => "Nueva tabla…";
    public override string CreateTable => "Crear tabla";
    public override string CreateTableTitle(string name) => $"Crear la tabla {name}";
    public override string SqlToRun => "SQL que se ejecutará";
    public override string NewTableMissing => "El SQL aparece cuando la tabla y sus columnas tienen nombre y tipo.";
    public override string NoKey => "Sin clave";
    public override string MakeAutomatic => "Numerar automáticamente";
    public override string NotAutomatic => "No numerar automáticamente";
    public override string MoveUp => "Subir";
    public override string MoveDown => "Bajar";
    public override string ForeignKeyOf(string name) => $"Clave foránea de {name}";
    public override string MakeIndexOn(string name) => $"Crear un índice en {name}";
    public override string ViewStructure => "Ver estructura";
    public override string ViewDefinition => "Ver definición";
    public override string Name(KinSQL.Desktop.Tables.TablePart part, bool isView) => part switch { KinSQL.Desktop.Tables.TablePart.Data => "Datos", KinSQL.Desktop.Tables.TablePart.Structure => "Estructura", KinSQL.Desktop.Tables.TablePart.Indexes => "Índices y claves", KinSQL.Desktop.Tables.TablePart.Definition => isView ? "Definición" : "DDL", _ => "Permisos" };
    public override string Name(Core.Structure.ConstraintKind kind) => kind switch { Core.Structure.ConstraintKind.Primary => "Clave primaria", Core.Structure.ConstraintKind.Unique => "Única", Core.Structure.ConstraintKind.Foreign => "Clave foránea", Core.Structure.ConstraintKind.Check => "Comprobación", _ => "Otra" };
    public override string Name(Core.Structure.DefinitionKind kind) => kind switch { Core.Structure.DefinitionKind.Index => "Índices", Core.Structure.DefinitionKind.Comment => "Comentarios", Core.Structure.DefinitionKind.Trigger => "Disparadores", Core.Structure.DefinitionKind.Grant => "Permisos", _ => "Tabla" };
    public override string Name(Core.Structure.GrantScope scope) => scope switch { Core.Structure.GrantScope.Object => "Aquí", Core.Structure.GrantScope.Schema => "Todo el esquema", _ => "Todo el servidor" };

    public override string Required => "obligatorio";

    public override string Pid => "PID";
    public override string ProcessesTitle => "Procesos y sesiones";
    public override string StatisticsTitle => "Estadísticas de la base de datos";
    public override string SessionCount(int count) => count == 1 ? "1 sesión" : $"{Number(count)} sesiones";
    public override string ActiveCount(int count) => count == 1 ? "1 activa" : $"{Number(count)} activas";
    public override string SearchSessions => "Buscar PID, usuario o aplicación…";
    public override string Application => "Aplicación";
    public override string OwnSession => "propia";
    public override string ActiveState => "Activa";
    public override string IdleState => "Inactiva";
    public override string IdleInTransactionState => "Inactiva en transacción";
    public override string WaitEvent => "Evento de espera";
    public override string WaitType => "Tipo de espera";
    public override string CurrentQuery => "Consulta actual";
    public override string LastQuery => "Última consulta";
    public override string InThisState => "En este estado";
    public override string SessionTitle(long id) => $"Sesión {id}";
    public override string QueryStarted => "Inicio de la consulta";
    public override string ClientAddress => "Cliente";
    public override string WaitsFor(string ids) => $"En espera del PID {ids}";
    public override string Blocks(string ids) => $"El PID {ids} espera a esta sesión";
    public override string KeepsConnection => "Conserva la conexión";
    public override string CancelQueryMore => "Cancelar consulta…";
    public override string EndSessionMore => "Terminar sesión…";
    public override string CancelQuery => "Cancelar la consulta";
    public override string EndSession => "Terminar la sesión";
    public override string CancelQueryText => "La aplicación recibe un error y conserva la conexión.";
    public override string EndSessionText => "Cierra la conexión y deshace su transacción abierta.";
    public override string StopQueryOf(long id) => $"Detener la consulta de {id}";
    public override string EndSessionOf(long id) => $"Terminar la sesión {id}";
    public override string RunningFor(string time) => $"lleva {time}";
    public override string StillBlocked => "El bloqueo seguirá activo";
    public override string StillBlockedText(long blocker, string state, string time, long id) => $"Lo mantiene el PID {blocker}, {state} desde hace {time}. Cancelar {id} no lo libera.";
    public override string SeeSession(long id) => $"Ver {id}";
    public override string SessionGone(long id) => $"La sesión {id} ya hacía otra cosa o había terminado. No se detuvo nada.";
    public override string QueryStopped(long id) => $"Se pidió al servidor cancelar la consulta de {id}";
    public override string SessionEnded(long id) => $"Se pidió al servidor terminar la sesión {id}";
    public override string OnlyOwnSessions => "Solo las sesiones que este usuario puede ver";
    public override string NoSessionSelected => "Elige una sesión para ver qué hace.";
    public override string NoSqlSeen => "El servidor no dice qué ejecuta. Puede requerir más permisos.";
    public override string LessThanASecond => "< 1 s";
    public override string ChooseConnectionText => "Esta herramienta muestra una base de datos. Elige antes una conexión.";
    public override string Asking => "Consultando al servidor…";
    public override string CouldNotRefresh => "No se pudo actualizar";
    public override string TotalSize => "Tamaño total";
    public override string SizeParts => "Datos, índices y otros";
    public override string SizeOfFile => "El archivo de la base";
    public override string SizeOfSchema => "Datos e índices";
    public override string Sessions => "Sesiones";
    public override string ActiveNow(int count) => count == 1 ? "1 activa en este instante" : $"{Number(count)} activas en este instante";
    public override string CacheHits => "Aciertos de caché";
    public override string CacheHitsText => "Bloques desde el último reinicio";
    public override string FreeSpace => "Espacio libre";
    public override string FreeSpaceText => "VACUUM lo devuelve al disco";
    public override string SchemaOf(string name) => $"Esquema {name}";
    public override string StorageByType => "Almacenamiento por tipo";
    public override string StorageOf(string name) => $"Distribución del tamaño total de {name}";
    public override string DataPart => "Datos";
    public override string OtherPart => "Otros";
    public override string UsedPart => "En uso";
    public override string FreePart => "Libre";
    public override string SizesByTable => "Tamaños por tabla";
    public override string RowsByTable => "Tablas";
    public override string OrderedBySize => "Ordenado por tamaño total";
    public override string EstimatedRows => "Filas estimadas";
    public override string TotalWord => "Total";
    public override string SizesNote => "Los tamaños se muestran redondeados. Las filas son estimaciones del catálogo.";
    public override string SqliteSizesNote => "SQLite no dice cuánto ocupa cada tabla. Las filas solo se conocen después de ANALYZE.";
    public override string TableTotal(int count) => count == 1 ? "1 tabla" : $"{Number(count)} tablas";
    public override string CopySql => "Copiar SQL";

    public override string NoConnectionHere => "No hay una conexión";

    public override string BackWord => "Volver";

    public override string Analyze => "Analizar";
    public override string AnalyzeQuery => "Analizar la consulta";
    public override string PlanTitle => "Plan de ejecución";
    public override string RealFigures => "Métricas reales";
    public override string OnlyEstimates => "Estimaciones";
    public override string CopyPlan => "Copiar plan";
    public override string BackToResults => "Volver a los resultados";
    public override string PlanChoice => "Forma de analizar";
    public override string PlanningTime => "Planificación";
    public override string ExecutionTime => "Ejecución";
    public override string RealRows => "Filas reales";
    public override string EstimatedCost => "Costo estimado";
    public override string Milliseconds(double value) => $"{Decimal(value, 3)} ms";
    public override string Operation => "Operación";
    public override string TimeMs => "Tiempo (ms)";
    public override string LoopsWord => "Bucles";
    public override string CostWord => "Costo";
    public override string PlanTimesNote => "Los tiempos y las filas son de cada bucle. El tiempo de un nodo incluye el de sus descendientes.";
    public override string PlanEstimatesNote => "Son estimaciones. La consulta no se ejecutó.";
    public override string Relation => "Relación";
    public override string IndexWord => "Índice";
    public override string ReturnedRows => "Filas devueltas";
    public override string DiscardedRows => "Filas descartadas";
    public override string MatchApplied => "Condición de búsqueda";
    public override string FilterApplied => "Filtro aplicado";
    public override string Analyzing => "Analizando la consulta…";
    public override string PlanMeasured => "Análisis completado · La consulta se ejecutó para medir tiempos y filas.";
    public override string PlanEstimated => "Análisis completado · La consulta no se ejecutó.";
    public override string PlanNotMeasured => "Análisis completado · La consulta cambia datos, así que no se ejecutó y solo hay estimaciones.";
    public override string PlanFailed => "No se pudo analizar la consulta";
    public override string PlanInTransaction => "Hay una transacción abierta. Guárdala o deshazla antes de analizar.";
    public override string NoPlanYet => "No se ha analizado ninguna consulta";
    public override string NoPlanYetText(string keys) => $"Analizar ({keys}) muestra cómo encuentra el servidor las filas de la sentencia donde está el cursor.";
    public override string AnalyzeOne => "Selecciona una sola sentencia para analizarla.";
    public override string ExpandStep => "Mostrar u ocultar lo que contiene";

    public override string Name(Core.Admin.PlanKind kind) => kind switch { Core.Admin.PlanKind.Limit => "Límite de filas", Core.Admin.PlanKind.Join => "Unión", Core.Admin.PlanKind.Sort => "Orden", Core.Admin.PlanKind.Group => "Agrupación", Core.Admin.PlanKind.Filter => "Filtro", Core.Admin.PlanKind.Scan => "Tabla completa", Core.Admin.PlanKind.IndexScan => "Índice", _ => "" };

    public override string DiagramCrumb => "Diagrama de esquema";
    public override string SearchTables => "Buscar tablas…";
    public override string ZoomIn => "Acercar";
    public override string ZoomOut => "Alejar";
    public override string ZoomReset => "Tamaño real";
    public override string FitAll => "Ajustar";
    public override string Inspector => "Inspector";
    public override string SelectedRelation => "Relación seleccionada";
    public override string SelectedTable => "Tabla seleccionada";
    public override string NothingSelected => "No hay nada seleccionado";
    public override string PrimaryKeyWord => "Clave primaria";
    public override string ForeignKeyWord => "Clave foránea";
    public override string DependentTable => "Tabla dependiente";
    public override string Cardinality => "Cardinalidad";
    public override string OneToMany => "Uno a muchos";
    public override string OneToOne => "Uno a uno";
    public override string RelationsOfSchema => "Relaciones del esquema";
    public override string RelationTotal(int count) => count == 1 ? "1 relación" : $"{Number(count)} relaciones";
    public override string MoreColumns(int count) => count == 1 ? "1 columna más" : $"{Number(count)} columnas más";
    public override string ColumnsWord => "Columnas";
    public override string ReferencesOut => "Referencia a";
    public override string ReferencesIn => "La referencian";
    public override string OpenTableAction => "Abrir tabla";
    public override string NoTablesHere => "El esquema no tiene tablas";
    public override string NoRelations => "Ninguna clave foránea une estas tablas.";
    public override string DiagramHelp => "Diagrama: las flechas lo mueven, + y − cambian su tamaño, Entrar abre la tabla seleccionada";

    public override string ReferencedTableLong => "Tabla referenciada";

    public override string SearchRoles => "Buscar roles…";
    public override string NewRole => "Nuevo rol";
    public override string NewAccount => "Nueva cuenta";
    public override string RoleKindSuper => "Superusuario";
    public override string RoleKindLogin => "Inicia sesión";
    public override string RoleKindGroup => "Grupo";
    public override string RoleSystem => "Del servidor";
    public override string ChangePassword => "Cambiar contraseña…";
    public override string ChangePasswordAction => "Cambiar contraseña";
    public override string ChangePasswordOf(string name) => $"Cambiar la contraseña de {name}";
    public override string ChangePasswordText => "Las sesiones abiertas continúan. Las siguientes necesitan la contraseña nueva.";
    public override string MemberOfWord => "Miembro de";
    public override string NoGroup => "Ninguno";
    public override string SessionsWord => "Conexiones";
    public override string SessionsOf(int now, int? most) => most is { } limit ? $"{Number(now)} de {Number(limit)}" : $"{Number(now)}, sin límite";
    public override string ExpiresWord => "Caduca";
    public override string NeverWord => "Nunca";
    public override string ExpiredWord => "Caducada";
    public override string CreateDatabasesWord => "Crear bases";
    public override string PermissionsIn(string schema) => $"Permisos en {schema}";
    public override string PermissionsInText => "Los permisos heredados se cambian en el grupo que los concede.";
    public override string OriginWord => "Origen";
    public override string MixedOrigin => "Mixto";
    public override string DirectOrigin => "Directo";
    public override string OwnerOrigin => "Propietario";
    public override string EveryoneOrigin => "Todos";
    public override string SchemaOrigin => "Toda la base";
    public override string ServerOrigin => "Todo el servidor";
    public override string NewMark => "Nuevo";
    public override string RemovedMark => "Quitado";
    public override string UnsavedChanges(int count) => count == 1 ? "1 cambio sin guardar" : $"{Number(count)} cambios sin guardar";
    public override string ApplyAccess(int count) => count == 1 ? "Aplicar cambio" : "Aplicar cambios";
    public override string NoAccessChanges => "Pulsa una celda para conceder o quitar un permiso";
    public override string NoAccessReadOnly => "La conexión es de solo lectura: los permisos se ven, pero no se cambian";
    public override string AccessAllowed(string privilege, string table) => $"{privilege} en {table}: permitido";
    public override string AccessDenied(string privilege, string table) => $"{privilege} en {table}: no permitido";
    public override string AccessFrom(string origin) => $"Viene de: {origin}. No se cambia desde aquí.";
    public override string AccessAlso(string origin) => $"Sin él, lo seguiría permitiendo: {origin}";
    public override string CannotEnter(string role, string schema) => $"{role} no puede usar el esquema {schema}";
    public override string CannotEnterText => "Sin el permiso USAGE, los de sus tablas no tienen efecto. Se añade al conceder uno.";
    public override string OnlyOwnRole => "Este usuario no tiene permiso para ver las demás cuentas";
    public override string AccessNotChanged(int count) => count == 1 ? "1 permiso sigue como estaba: lo concedió otro usuario, y solo ese usuario o un superusuario puede quitarlo." : $"{Number(count)} permisos siguen como estaban: los concedió otro usuario, y solo ese usuario o un superusuario puede quitarlos.";
    public override string ChooseRole => "Elige un rol para ver qué puede hacer";
    public override string RoleType => "Tipo";
    public override string FromHost => "Entra desde";
    public override string FromHostHelp => "Una dirección, o % para cualquiera.";
    public override string NewPassword => "Contraseña nueva";
    public override string RepeatPassword => "Repite la contraseña";
    public override string PasswordsDiffer => "Las contraseñas no coinciden";
    public override string PasswordLetters => "La contraseña solo admite letras sin acentos, números y signos del teclado: otros caracteres no los leen igual todos los clientes.";
    public override string PasswordInClear => "Esta conexión no está cifrada";
    public override string PasswordInClearText => "La contraseña nueva viajaría tal cual hasta el servidor, y alguien en la red podría leerla.";
    public override string RoleExists(string name) => $"Ya existe uno llamado {name}";
    public override string CreateRoleAction => "Crear rol";
    public override string CreateAccountAction => "Crear cuenta";
    public override string RolesCount(int count) => count == 1 ? "1 rol" : $"{Number(count)} roles";
    public override string UnsavedAccess(int count) => count == 1 ? "1 cambio de permisos" : $"{Number(count)} cambios de permisos";

    public override string NewCopy => "Nueva copia";
    public override string CopyContent => "Contenido";
    public override string CopyAll => "Todo";
    public override string CopyStructure => "Estructura";
    public override string CopyData => "Datos";
    public override string CopyFormat => "Formato";
    public override string CopyTables => "Tablas";
    public override string FormatDump => "Personalizado (.dump)";
    public override string FormatDumpHelp => "Comprimido. Se restaura en un solo paso: todo o nada.";
    public override string FormatSqlHelp => "Texto que cualquier cliente puede ejecutar.";
    public override string FormatFile => "Base de datos (.db)";
    public override string FormatFileHelp => "La misma base en otro archivo, aunque otros la estén usando.";
    public override string WithRoutines => "También rutinas y eventos";
    public override string AllTablesOf(int count) => $"Todas · {TableTotal(count)}";
    public override string SomeTables(int count, int all) => $"{count} de {all} tablas";
    public override string ChooseAllTables => "Todas las tablas";
    public override string SaveIn => "Guardar en";
    public override string ChooseWord => "Elegir…";
    public override string EqualCommand => "Comando equivalente";
    public override string UsesProgram(string program) => $"Usa {program}, encontrado en este equipo.";
    public override string UsesNoProgram => "La copia la hace SQLite: no hace falta ningún programa.";
    public override string LooksForProgram => "Buscando el programa que hace la copia…";
    public override string NoProgram(string names) => $"{names} no está en este equipo";
    public override string NoProgramText(string server) => $"La copia se hace con el programa del motor. Viene con las herramientas de cliente de {server}. Si está en otra carpeta, elígela. La versión tiene que ser la del servidor o una posterior.";
    public override string ChooseProgramFolder => "Elegir carpeta…";
    public override string CreateCopy => "Crear copia";
    public override string CopyingNow(string size) => $"Copiando… {size}";
    public override string CopyDone(string file, string size, TimeSpan time) => $"{file} está completa · {size} · {Duration(time)}";
    public override string CopyFailed => "La copia no se hizo";
    public override string CopyCanceled => "La copia se detuvo y su archivo se borró";
    public override string CopyWarnings => "El programa avisó de algo";
    public override string CopyExists(string file) => $"Ya existe un archivo {file}. La copia nueva ocupará su lugar cuando esté completa.";
    public override string ReplaceFile => "Reemplazar archivo";
    public override string CopyNeedsPlace => "Elige dónde guardarla: la carpeta tiene que existir.";
    public override string CopiesMade => "Copias hechas desde este equipo";
    public override string CopiesMadeText => "KinSQL guarda la lista, no los archivos.";
    public override string NoCopies => "Todavía no hay copias de esta conexión";
    public override string FileWord => "Archivo";
    public override string DateWord => "Fecha";
    public override string SizeWord => "Tamaño";
    public override string CopyComplete => "Completa";
    public override string CopyMissing => "No encontrada";
    public override string CopyChanged => "Modificada";
    public override string CopyChangedText => "El archivo no tiene el tamaño que tenía al hacerse";
    public override string RestoreWord => "Restaurar…";
    public override string LocateWord => "Localizar…";
    public override string RestoreFromFile => "Restaurar desde archivo…";
    public override string RestoreTitle(string file) => $"Restaurar {file}";
    public override string RestoreInto(string database, string server) => $"En {database} · {server}";
    public override string RestoreAction => "Restaurar";
    public override string RestoreAdds => "Crear lo que falta";
    public override string RestoreAddsText => "Si algo de la copia ya existe, se detiene y no cambia nada.";
    public override string RestoreReplaces => "Reemplazar lo que hay";
    public override string RestoreReplacesText => "Borra las tablas que están en la copia y las crea de nuevo. Lo escrito después de la copia se pierde.";
    public override string RestoreFileText => "Toda la base se reemplaza por la de la copia. Lo escrito después se pierde.";
    public override string RestoreOwners => "Conservar propietarios y permisos";
    public override string RestoreOwnersText => "Los roles de la copia tienen que existir en este servidor.";
    public override string RestoringNow => "Restaurando…";
    public override string RestoreDone(string file, TimeSpan time) => $"{file} se restauró en {Duration(time)}";
    public override string RestoreFailed => "La copia no se restauró: la base está como estaba";
    public override string RestoreStopped => "La restauración se detuvo";
    public override string RestoreStoppedText => "El servidor deshace lo que no terminó. Revisa las tablas antes de seguir.";
    public override string RestoreNeedsWriting => "La conexión es de solo lectura: permite los cambios para restaurar";
    public override string AuthorityNeeded => "El programa no siempre puede usar las autoridades del sistema. Elige el archivo de la autoridad en la conexión.";
    public override string CopyFirst => "Hacer una copia antes…";

    public override string CopyFormatSql => "SQL (.sql)";
    public override string CopySearchTables => "Buscar tablas…";

    public override string RestoreNote(string file) => $"-- Restaurada desde {file}";

    public override string OpenTabs => "Pestañas abiertas";

    public override string ConnectionAddress => "Dirección de la conexión";

    public override string EditNeedsWriting => "Esta conexión es de solo lectura. Para editar las filas hay que permitir los cambios.";

    public override string StopNeedsWriting => "Esta conexión es de solo lectura";
    public override string StopNeedsWritingText => "Detener una consulta o una sesión cambia el trabajo de otra persona. Para hacerlo, permite los cambios en esta conexión.";
    public override string StopNotSent => "No se detuvo nada";
    public override string StopNotSentText => "La conexión cambió mientras la pregunta estaba abierta, así que la orden no se envió.";
    public override string HiddenWritesInTransaction => "Aquí el servidor no distingue un SELECT que llama a una función que cambia datos de uno que solo lee: se ejecuta sin preguntar.";
    public override string ReadsAskInTransaction => "Aquí el servidor no puede rechazar lo que una consulta cambia a través de una función, así que cada consulta pregunta antes de ejecutarse.";

    public override string PartCanStay => "Una parte puede quedar guardada";

    public override string IfAStatementFails => "Si el servidor no admite una sentencia";
}
