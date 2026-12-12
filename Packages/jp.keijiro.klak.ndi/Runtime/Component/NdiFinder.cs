using System.Collections.Generic;

namespace Klak.Ndi {

public static class NdiFinder
{
    // Restart shared discovery on the main thread. Pass null to clear the hint.
    public static void SetExtraAddress(System.Net.IPAddress address)
      => SharedInstance.InitializeFind(address?.ToString());

    public static IEnumerable<string> sourceNames => EnumerateSourceNames();

    public static IEnumerable<string> EnumerateSourceNames()
    {
        var list = new List<string>();
        lock (SharedInstance.FindLock)
        {
            var find = SharedInstance.Find;
            if (find == null) return list;
            foreach (var source in find.CurrentSources)
                list.Add(source.NdiName);
        }
        return list;
    }
}

} // namespace Klak.Ndi
