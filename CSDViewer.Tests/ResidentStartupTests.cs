using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;

namespace CSDViewer.Tests;

public class ResidentStartupTests
{
    [Fact]
    public async Task ConcurrentLaunches_AreBufferedForOneResidentInArrivalOrder()
    {
        string pipeName = CreatePipeName();
        var requests = new StartupRequestBuffer();
        using var resident = SingleInstanceBroker.TryStart(pipeName, requests.Enqueue);
        Assert.NotNull(resident);
        using var secondResident = SingleInstanceBroker.TryStart(pipeName, requests.Enqueue);
        Assert.Null(secondResident);

        var received = new ConcurrentQueue<string[]>();
        string[] first = [@"C:\文書 フォルダー\最初.xdw"];
        await SingleInstanceBroker.ForwardAsync(pipeName, first);
        await SingleInstanceBroker.ForwardAsync(pipeName, []);

        requests.Attach(received.Enqueue);
        Assert.Collection(received, paths => Assert.Equal(first, paths), Assert.Empty);
        string[] documents = Enumerable.Range(0, 8).Select(index => $@"C:\文書 フォルダー\文書{index}.xbd").ToArray();
        await Task.WhenAll(documents.Select(path => SingleInstanceBroker.ForwardAsync(pipeName, [path])));
        Assert.Equal(documents, received.Skip(2).Select(Assert.Single).OrderBy(path => path));
    }

    [Fact]
    public async Task InvalidRequest_DoesNotStopResidentFromAcceptingNextLaunch()
    {
        string pipeName = CreatePipeName();
        var requests = new ConcurrentQueue<string[]>();
        using var resident = SingleInstanceBroker.TryStart(pipeName, requests.Enqueue);
        Assert.NotNull(resident);

        using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await client.ConnectAsync(timeout.Token);
            var header = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(header, StartupSettings.RequestByteLimit + 1);
            await client.WriteAsync(header, timeout.Token);
            Assert.Equal(0, await client.ReadAsync(new byte[1], timeout.Token));
        }

        await SingleInstanceBroker.ForwardAsync(pipeName, []);
        Assert.Empty(Assert.Single(requests));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    public void StartupViewer_SwitchExchangesTheClickAssignments(bool openInDocuWorksWithControl, bool controlPressed, bool expected)
    {
        Assert.Equal(expected, Program.ShouldOpenInDocuWorks(controlPressed, openInDocuWorksWithControl));
    }

    [Fact]
    public void StartupDocumentPaths_ResolveRelativePathsAndFileUrisAndIgnoreUnsupportedFiles()
    {
        string launchDirectory = Path.Combine(Path.GetTempPath(), "起動元 フォルダー");
        string[] expected = [Path.Combine(launchDirectory, "文書 1.XDW"), Path.Combine(launchDirectory, "文書 2.xbd")];
        string[] args = ["文書 1.XDW", new Uri(expected[1]).AbsoluteUri, "対象外.txt"];

        Assert.Equal(expected, StartupDocumentPaths.Resolve(args, launchDirectory));
    }

    [Fact]
    public async Task Executable_WithoutDocumentsForwardsToResidentBeforeLoadingWpf()
    {
        DirectoryInfo application = Directory.CreateTempSubdirectory("CSDViewer-startup-");
        DirectoryInfo launch = application.CreateSubdirectory("起動元 フォルダー");
        string assembly = typeof(Program).Assembly.Location;
        string source = Path.GetDirectoryName(assembly)!;
        string name = Path.GetFileNameWithoutExtension(assembly);
        string[] files = [$"{name}.exe", $"{name}.dll", $"{name}.deps.json", $"{name}.runtimeconfig.json"];
        try
        {
            foreach (string file in files.Take(3))
                File.Copy(Path.Combine(source, file), Path.Combine(application.FullName, file));

            // WPFを使えない状態にして、転送だけで終了することを確かめる。
            File.WriteAllText(Path.Combine(application.FullName, files[3]), """
                {"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}
                """);
            string pipeName = SingleInstanceBroker.GetApplicationPipeName(application.FullName + Path.DirectorySeparatorChar);
            var received = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var resident = SingleInstanceBroker.TryStart(pipeName, paths => received.TrySetResult(paths));
            Assert.NotNull(resident);

            var startInfo = new ProcessStartInfo(Path.Combine(application.FullName, files[0]))
            {
                WorkingDirectory = launch.FullName,
                UseShellExecute = false,
                RedirectStandardError = true
            };
            using var process = Process.Start(startInfo)!;
            try
            {
                Task<string> errors = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
                Assert.True(process.ExitCode == 0, await errors);
                Assert.Empty(await received.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
            }
        }
        finally
        {
            foreach (string file in files)
                File.Delete(Path.Combine(application.FullName, file));
            launch.Delete();
            application.Delete();
        }
    }

    private static string CreatePipeName() => "CSDViewer.Tests." + Guid.NewGuid().ToString("N");
}
