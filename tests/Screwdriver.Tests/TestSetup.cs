using System;
using System.Runtime.CompilerServices;
using Screwdriver.Core;

namespace System.Runtime.CompilerServices
{
    /// <summary>.NET Framework'te bulunmadığı için burada tanımlanır; derleyici adından tanır.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class ModuleInitializerAttribute : Attribute { }
}

namespace Screwdriver.Tests
{
    internal static class TestSetup
    {
        /// <summary>Testler Türkçe metinleri bekler; sonuç, çalıştığı bilgisayarın diline bağlı olmasın.</summary>
        [ModuleInitializer]
        internal static void UseTurkish() => L.Use(L.Turkish);
    }
}
