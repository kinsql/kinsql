using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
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
    public override string EncryptionVerified => "Cifrada, certificado verificado";
    public override string EncryptionRequired => "Cifrada";
    public override string EncryptionPreferred => "Cifrada si está disponible";
    public override string Connect => "Conectar";
    public override string EncryptionLabel => "Cifrado";
    public override string HostNeeded => "Falta el servidor.";
    public override string Disconnect => "Desconectar";
    public override string Run => "Ejecutar";
    public override string Cancel => "Cancelar";

    public override string NotConnected => "Sin conexión";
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
    public override string Development => "Desarrollo";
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
    public override string CloseRunningTab => "Una consulta sigue en marcha en esta pestaña. Se cancelará.";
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
    public override string UseSsh => "Conectar a través de un servidor SSH";
    public override string UseJump => "Llegar a él a través de otro servidor SSH";
    public override string SshLoginLabel => "Iniciar sesión con";
    public override string SshKey => "Archivo de clave";
    public override string SshAgent => "Agente SSH";
    public override string Certificates => "Certificados";
    public override string AuthorityFile => "Certificado de la autoridad (PEM)";
    public override string CertificateFile => "Certificado del usuario (PEM)";
    public override string CertificateKeyFile => "Clave de ese certificado (PEM)";
    public override string SshIncomplete => "El servidor SSH necesita servidor, un puerto válido, usuario y, para entrar con una clave, su archivo.";
    public override string CertificateIncomplete => "Un certificado del usuario necesita su clave, y la clave su certificado.";
    public override string FileMissing(string file) => $"No existe el archivo {file}";
    public override string PasswordOf(string who) => $"Contraseña de {who}";
    public override string PassphraseOf(string file) => $"Frase de paso de la clave {file}";
    public override string TrustQuestion(HostKey key) => $"El servidor SSH {key.Host}:{key.Port} no es conocido.\n\n{key.Type}\n{key.Fingerprint}\n\nCompárala con la que da el administrador. Si es distinta, alguien podría estar leyendo la conexión.";
    public override string HostNotTrusted(HostKey key) => $"No se aceptó el servidor SSH {key.Host}.";
    public override string HostChanged(HostKey key) => $"LA CLAVE DEL SERVIDOR SSH {key.Host} HA CAMBIADO. Alguien podría estar en medio de la conexión, así que no se hizo. Clave nueva: {key.Fingerprint}. Si el administrador confirma el cambio, usa Olvidar servidores SSH, o corrige el archivo known_hosts de OpenSSH.";
    public override string Kind(SuggestionKind kind) => kind switch
    {
        SuggestionKind.Table => "tabla",
        SuggestionKind.View => "vista",
        SuggestionKind.Schema => "esquema",
        SuggestionKind.Alias => "tabla",
        SuggestionKind.Function => "función",
        _ => "",
    };
}
