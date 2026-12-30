using KinSQL.Core.Connections;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Ssh;

namespace KinSQL.Desktop.Shell;

internal static class Errors
{
    public static string Describe(Exception error)
    {
        if (error is UnsafeServerException unsafeServer) return unsafeServer.IsTooOld ? Texts.Current.ServerTooOld : Texts.Current.ServerUnsafe;
        if (error is QueryRefusedException refused) return Texts.Current.Refused(refused.Refusal);
        if (error is UnknownHostException unknown) return Texts.Current.HostNotTrusted(unknown.Key);
        if (error is ChangedHostException changed) return Texts.Current.HostChanged(changed.Key);
        var text = error.Message;
        for (var inner = error.InnerException; inner != null; inner = inner.InnerException)
        {
            if (!text.Contains(inner.Message)) text += $" ({inner.Message})";
        }
        return text;
    }
}
