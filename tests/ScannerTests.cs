using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using DevFolderCleaner;

internal static class ScannerTests
{
    private static int assertions;
    private static void Assert(bool value, string name)
    {
        if (!value) throw new Exception("FAIL: " + name);
        assertions++; Console.WriteLine("PASS: " + name);
    }
    private static void Reject(Action action, string name)
    {
        try { action(); } catch (IOException) { Assert(true, name); return; }
        throw new Exception("FAIL: " + name);
    }
    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, content);
    }
    public static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "dfc-tests-" + Guid.NewGuid().ToString("N"));
        string junction = Path.Combine(root, "linked-project");
        string innerLink = Path.Combine(root, "alpha", "node_modules", "linked-package");
        try
        {
            Write(Path.Combine(root, "alpha", "package.json"), "{}");
            Write(Path.Combine(root, "alpha", "src", "index.js"), "source stays here");
            Write(Path.Combine(root, "alpha", "node_modules", "a", "index.js"), "12345");
            Write(Path.Combine(root, "alpha", "node_modules", "a", "node_modules", "b", "index.js"), "123");
            Write(Path.Combine(root, "beta", "package.json"), "{}");
            Write(Path.Combine(root, "beta", "node_modules", "index.js"), "1234567890123456");
            Write(Path.Combine(root, "orphan", "node_modules", "file.js"), "excluded");
            Write(Path.Combine(root, ".git", "hidden", "package.json"), "{}");
            Write(Path.Combine(root, ".git", "hidden", "node_modules", "file.js"), "excluded");
            var multi = Scanner.ScanFolders(new[] { Path.Combine(root, "alpha"), Path.Combine(root, "missing"), Path.Combine(root, "beta"), root }, CancellationToken.None, null);
            Assert(multi.Items.Count == 2 && multi.Items.Sum(x => x.Bytes) == 24, "Overlapping folders counted once");
            Assert(multi.Items[0].Project == "beta" && multi.Items[0].Root == Path.Combine(root, "beta"), "Combined results retain their own scan root");
            Assert(multi.Warnings.Any(x => x.Contains("missing")), "Missing folder does not stop other scans");
            foreach (var item in multi.Items) Scanner.ValidateForRecycle(item.Root, item);
            var result = Scanner.Scan(root, CancellationToken.None, null);
            Assert(result.Items.Count == 2, "Only package-backed candidates; no nested duplicates");
            Assert(result.Items[0].Project == "beta", "Largest folders first");
            Assert(result.Items.Sum(x => x.Bytes) == 24, "Correct byte totals");
            Assert(result.Items.Sum(x => x.Files) == 3, "Correct file totals");
            Assert(result.Items.All(x => !x.Selected), "Nothing selected automatically");
            Assert(result.Warnings.Count == 1, "Unrecognized dependency folders explained");
            Scanner.ValidateForRecycle(root, result.Items[0]); Assert(true, "Valid candidate accepted");
            Reject(() => Scanner.ValidateForRecycle(Path.Combine(root, "alpha"), result.Items[0]), "Outside-root candidate rejected");
            Reject(() => Scanner.ValidateForRecycle(Path.Combine(root, "bet"), result.Items[0]), "Sibling prefix rejected");
            Reject(() => Scanner.ValidateForRecycle(root, new Candidate { Path = Path.Combine(root, "alpha", "src") }), "Source directory rejected");
            Reject(() => Scanner.ValidateRoot(Path.Combine(root, "alpha", "node_modules", "a")), "Roots inside dependencies rejected");
            var cancel = new CancellationTokenSource(); cancel.Cancel();
            try { Scanner.Scan(root, cancel.Token, null); throw new Exception("Cancellation ignored"); }
            catch (OperationCanceledException) { Assert(true, "Cancelled scan stops"); }
            cancel.Dispose();
            Assert(Scanner.Size(1024) == (1.0).ToString("0.0") + " KB", "Readable sizes");
            // Junctions need no elevation and use only randomly generated fixture paths.
            MakeJunction(junction, Path.Combine(root, "alpha"));
            result = Scanner.Scan(root, CancellationToken.None, null);
            Assert(result.Items.Count == 2 && result.Warnings.Any(x => x.Contains("linked folder")), "Junction traversal skipped");
            Reject(() => Scanner.ValidateRoot(junction), "Linked scan root rejected");
            MakeJunction(innerLink, Path.Combine(root, "beta", "node_modules"));
            result = Scanner.Scan(root, CancellationToken.None, null);
            var alpha = result.Items.Single(x => x.Project == "alpha");
            Assert(!alpha.CanRecycle && alpha.Bytes == 8, "Internal junction blocks cleanup without counting linked files");
            Reject(() => Scanner.ValidateForRecycle(root, alpha), "New links rejected by cleanup revalidation");
            File.Delete(Path.Combine(root, "beta", "package.json"));
            Reject(() => Scanner.ValidateForRecycle(root, result.Items.Single(x => x.Project == "beta")), "Missing manifest rejected on revalidation");
            Assert(File.ReadAllText(Path.Combine(root, "alpha", "src", "index.js")) == "source stays here", "Source files untouched");
            Console.WriteLine("All " + assertions + " assertions passed."); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(innerLink)) Directory.Delete(innerLink);
            if (Directory.Exists(junction)) Directory.Delete(junction);
            // Delete only the unique fixture tree this test created, after removing junctions.
            if (Path.GetDirectoryName(root).TrimEnd('\\').Equals(Path.GetTempPath().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(root).StartsWith("dfc-tests-", StringComparison.Ordinal) && Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
    private static void MakeJunction(string path, string target)
    {
        var start = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + path + "\" \"" + target + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using (var process = Process.Start(start))
        {
            process.WaitForExit(); if (process.ExitCode != 0) throw new Exception("Could not create fixture junction: " + process.StandardError.ReadToEnd());
        }
    }
}
