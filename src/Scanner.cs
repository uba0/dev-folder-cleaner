using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace DevFolderCleaner
{
    public sealed class Candidate
    {
        public string Path { get; set; }
        public string Root { get; internal set; }
        public string Project { get; set; }
        public long Bytes;
        public long Files;
        public string Warning { get; set; }
        public string WarningVisibility { get { return CanRecycle ? "Collapsed" : "Visible"; } }
        public string DisplaySize { get { return Scanner.Size(Bytes); } }
        public string FileCount { get { return Files.ToString("N0") + (Files == 1 ? " file" : " files"); } }
        public bool Selected { get; set; }
        public bool CanRecycle { get { return String.IsNullOrEmpty(Warning); } }
    }

    public sealed class ScanResult
    {
        public readonly List<Candidate> Items = new List<Candidate>();
        public readonly List<string> Warnings = new List<string>();
    }

    public static class Scanner
    {
        public static string Normalize(string path)
        {
            string full = System.IO.Path.GetFullPath(path);
            string root = System.IO.Path.GetPathRoot(full);
            return full.Length == root.Length ? full : full.TrimEnd('\\', '/');
        }

        public static void ValidateRoot(string root)
        {
            root = Normalize(root);
            if (!Directory.Exists(root)) throw new IOException("Choose an existing folder.");
            CheckAncestors(root);
            for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent)
                if (dir.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Choose a project folder or its parent, outside node_modules.");
        }

        private static void CheckAncestors(string path)
        {
            for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked folders and junctions are excluded: " + dir.FullName);
        }

        public static ScanResult ScanFolders(IEnumerable<string> roots, CancellationToken token, Action<string> progress)
        {
            var combined = new ScanResult();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in roots)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var root = Normalize(folder);
                    var part = Scan(root, token, progress);
                    foreach (var candidate in part.Items)
                    {
                        if (!seen.Add(candidate.Path)) continue;
                        candidate.Root = root;
                        combined.Items.Add(candidate);
                    }
                    combined.Warnings.AddRange(part.Warnings);
                }
                catch (IOException ex) { combined.Warnings.Add(folder + ": " + ex.Message); }
                catch (UnauthorizedAccessException ex) { combined.Warnings.Add(folder + ": " + ex.Message); }
                catch (ArgumentException ex) { combined.Warnings.Add(folder + ": " + ex.Message); }
                catch (NotSupportedException ex) { combined.Warnings.Add(folder + ": " + ex.Message); }
            }
            combined.Items.Sort((a,b) => b.Bytes.CompareTo(a.Bytes));
            return combined;
        }

        public static ScanResult Scan(string root, CancellationToken token, Action<string> progress)
        {
            root = Normalize(root);
            ValidateRoot(root);
            var result = new ScanResult();
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                string path = pending.Pop();
                if (progress != null) progress(path);
                try
                {
                    foreach (string child in Directory.GetDirectories(path))
                    {
                        token.ThrowIfCancellationRequested();
                        try
                        {
                            var info = new DirectoryInfo(child);
                            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                            {
                                result.Warnings.Add("Skipped linked folder: " + child);
                                continue;
                            }
                            if (info.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase))
                            {
                                if (File.Exists(System.IO.Path.Combine(path, "package.json")))
                                    result.Items.Add(Measure(child, token));
                                else result.Warnings.Add("Skipped node_modules without a sibling package.json: " + child);
                                continue;
                            }
                            if (info.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                                info.Name.Equals(".svn", StringComparison.OrdinalIgnoreCase) ||
                                info.Name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase) ||
                                info.Name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)) continue;
                            pending.Push(child);
                        }
                        catch (UnauthorizedAccessException e) { result.Warnings.Add(child + ": " + e.Message); }
                        catch (IOException e) { result.Warnings.Add(child + ": " + e.Message); }
                    }
                }
                catch (UnauthorizedAccessException e) { result.Warnings.Add(path + ": " + e.Message); }
                catch (IOException e) { result.Warnings.Add(path + ": " + e.Message); }
            }
            result.Items.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            return result;
        }

        public static Candidate Measure(string path, CancellationToken token)
        {
            var item = new Candidate { Path = Normalize(path), Project = Directory.GetParent(path).Name };
            var pending = new Stack<string>();
            pending.Push(path);
            while (pending.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                string current = pending.Pop();
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    {
                        item.Warning = "Contains links; excluded";
                        continue;
                    }
                    foreach (string file in Directory.GetFiles(current))
                    {
                        token.ThrowIfCancellationRequested();
                        var info = new FileInfo(file);
                        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            item.Warning = "Contains links; excluded";
                            continue;
                        }
                        item.Bytes += info.Length;
                        item.Files++;
                    }
                    foreach (string dir in Directory.GetDirectories(current)) pending.Push(dir);
                }
                catch (UnauthorizedAccessException) { item.Warning = "Not fully readable; excluded"; }
                catch (IOException) { item.Warning = "Files unavailable; excluded"; }
            }
            return item;
        }

        public static void ValidateForRecycle(string root, Candidate item)
        {
            root = Normalize(root);
            ValidateRoot(root);
            string path = Normalize(item.Path);
            if (!path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Folder is outside the scanned location.");
            if (!new DirectoryInfo(path).Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Only node_modules folders can be recycled.");
            CheckAncestors(path);
            var drive = new DriveInfo(System.IO.Path.GetPathRoot(path));
            if (drive.DriveType != DriveType.Fixed)
                throw new IOException("Cleanup is supported only on local fixed drives.");
            if (!File.Exists(System.IO.Path.Combine(Directory.GetParent(path).FullName, "package.json")))
                throw new IOException("The project's package.json is missing. Scan again.");
            Candidate fresh = Measure(path, CancellationToken.None);
            if (!fresh.CanRecycle) throw new IOException(fresh.Warning);
        }

        public static string Size(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double size = bytes; int unit = 0;
            while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
            return size.ToString(unit == 0 ? "0" : "0.0") + " " + units[unit];
        }
    }
}
