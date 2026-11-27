using System;

namespace TestLocator
{
    class Program
    {
        static int Main()
        {
            try
            {
                return AgyTelemetryVerifier.RunAll();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[FAIL] " + ex);
                return 1;
            }
        }
    }
}
