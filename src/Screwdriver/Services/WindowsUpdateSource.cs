using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Screwdriver.Services
{
    public sealed class WindowsUpdateOffer
    {
        public string UpdateId { get; set; } = "";
        public string HardwareId { get; set; } = "";
    }

    /// <summary>Windows Update'in bu bilgisayara sunduğu sürücüleri sorar; hiçbir şey indirmez ya da kurmaz.</summary>
    public static class WindowsUpdateSource
    {
        public static Task<IReadOnlyList<WindowsUpdateOffer>> GetOffersAsync() => Task.Run<IReadOnlyList<WindowsUpdateOffer>>(() =>
        {
            var type = Type.GetTypeFromProgID("Microsoft.Update.Session", throwOnError: true);
            dynamic session = Activator.CreateInstance(type)!;
            session.ClientApplicationID = "Screwdriver";
            dynamic result = session.CreateUpdateSearcher().Search("IsInstalled=0 and Type='Driver'");

            var offers = new List<WindowsUpdateOffer>();
            for (var i = 0; i < (int)result.Updates.Count; i++)
            {
                dynamic update = result.Updates.Item(i);
                offers.Add(new WindowsUpdateOffer
                {
                    UpdateId = ((string)update.Identity.UpdateID).ToLowerInvariant(),
                    HardwareId = (string)update.DriverHardwareID ?? "",
                });
            }
            return offers;
        });
    }
}
