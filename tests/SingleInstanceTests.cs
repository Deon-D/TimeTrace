using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using TimeTrace;

internal static class SingleInstanceTests
{
    private static int checks;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        checks++;
    }

    private static Process Child(string mode, string identity)
    {
        return Process.Start(new ProcessStartInfo
        {
            FileName = Assembly.GetExecutingAssembly().Location,
            Arguments = mode + " " + identity,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true
        });
    }

    private static void Finished(Process child, string name)
    {
        if (!child.WaitForExit(5000)) { child.Kill(); throw new Exception("Timed out: " + name); }
        Check(child.ExitCode == 0, name + " exits successfully: " + child.StandardError.ReadToEnd());
    }

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "--probe")
            {
                using (SingleInstance secondary = new SingleInstance(args[1]))
                {
                    if (secondary.IsPrimary) return 2;
                    secondary.RequestRestore();
                    return 0;
                }
            }
            if (args.Length == 2 && args[0] == "--abandon")
            {
                SingleInstance abandoned = new SingleInstance(args[1]);
                if (!abandoned.IsPrimary) return 3;
                Console.WriteLine("READY");
                Console.Out.Flush();
                Console.ReadLine();
                // Intentional test process exit without Dispose: simulate a crash.
                Environment.Exit(0);
            }

            string identity = "TimeTrace-SingleInstanceTest-" + Guid.NewGuid().ToString("N");
            using (SingleInstance primary = new SingleInstance(identity))
            using (ManualResetEvent restored = new ManualResetEvent(false))
            {
                Check(primary.IsPrimary, "first process owns the mutex");
                using (Process secondary = Child("--probe", identity)) Finished(secondary, "second process is rejected");
                primary.Listen(new SynchronizationContext(), delegate { restored.Set(); });
                Check(restored.WaitOne(5000), "restore requested before Listen is delivered");
                restored.Reset();
                using (Process secondary = Child("--probe", identity)) Finished(secondary, "later process is rejected");
                Check(restored.WaitOne(5000), "restore requested after Listen is delivered");
                using (SingleInstance unrelated = new SingleInstance(identity + "-other"))
                    Check(unrelated.IsPrimary, "separate test identity is independent");
            }
            using (SingleInstance reopened = new SingleInstance(identity))
                Check(reopened.IsPrimary, "normal exit releases ownership");

            string crashIdentity = identity + "-crash";
            using (Process crashing = Child("--abandon", crashIdentity))
            {
                var ready = crashing.StandardOutput.ReadLineAsync();
                if (!ready.Wait(5000)) { crashing.Kill(); throw new Exception("Timed out: crash test initialization"); }
                Check(ready.Result == "READY", "crash test process owns the gate");
                // Preserve the kernel object after its owner dies, forcing
                // WaitOne to acquire an abandoned mutex rather than a new one.
                using (Mutex retained = Mutex.OpenExisting("Local\\" + crashIdentity))
                {
                    crashing.StandardInput.WriteLine("exit");
                    Finished(crashing, "crash simulation");
                    using (SingleInstance recovered = new SingleInstance(crashIdentity))
                        Check(recovered.IsPrimary, "abandoned mutex is recovered");
                }
            }
            Console.WriteLine("Passed " + checks + " single-instance checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
