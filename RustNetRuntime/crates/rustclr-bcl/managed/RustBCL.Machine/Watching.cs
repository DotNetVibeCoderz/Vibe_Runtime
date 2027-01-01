// FileSystemWatcher. No host here reports a change in a folder, so a watcher
// looks: every second it lists what it watches and tells what is different,
// less often if that is much work (a web site watches its whole folder). A file made and deleted between two looks is not seen.
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading;

namespace System.IO
{
    public class FileSystemEventArgs : EventArgs
    {
        public FileSystemEventArgs(WatcherChangeTypes changeType, string directory, string name)
        {
            ChangeType = changeType;
            Name = name;
            FullPath = string.IsNullOrEmpty(name) ? directory : Path.Combine(directory, name);
        }

        public WatcherChangeTypes ChangeType { get; }
        public string FullPath { get; }
        public string Name { get; }
    }

    public class RenamedEventArgs : FileSystemEventArgs
    {
        public RenamedEventArgs(WatcherChangeTypes changeType, string directory, string name, string oldName) : base(changeType, directory, name)
        {
            OldName = oldName;
            OldFullPath = string.IsNullOrEmpty(oldName) ? directory : Path.Combine(directory, oldName);
        }

        public string OldFullPath { get; }
        public string OldName { get; }
    }

    public class ErrorEventArgs : EventArgs
    {
        readonly Exception _exception;
        public ErrorEventArgs(Exception exception) { _exception = exception; }
        public virtual Exception GetException() => _exception;
    }

    public delegate void FileSystemEventHandler(object sender, FileSystemEventArgs e);
    public delegate void RenamedEventHandler(object sender, RenamedEventArgs e);
    public delegate void ErrorEventHandler(object sender, ErrorEventArgs e);

    public struct WaitForChangedResult
    {
        public WatcherChangeTypes ChangeType { get; set; }
        public string Name { get; set; }
        public string OldName { get; set; }
        public bool TimedOut { get; set; }
    }

    public class FileSystemWatcher : Component, ISupportInitialize
    {
        const int Every = 1000, EveryMany = 4000, AtMost = 10_000;

        readonly struct Seen
        {
            internal readonly bool Folder;
            internal readonly long Written, Length;
            internal Seen(bool folder, long written, long length) { Folder = folder; Written = written; Length = length; }
            internal bool Same(Seen o) => Folder == o.Folder && Written == o.Written && Length == o.Length;
        }

        readonly object _lock = new();
        readonly NormalizedFilters _filters = new();
        string _path = "";
        bool _on, _starting, _disposed;
        Timer _timer;
        Dictionary<string, Seen> _last;
        long _took; // ms, the last look

        public FileSystemWatcher() { }
        public FileSystemWatcher(string path) { Check(path); _path = path; }
        public FileSystemWatcher(string path, string filter) : this(path) { Filter = filter ?? throw new ArgumentNullException(nameof(filter)); }

        static void Check(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (path.Length == 0) throw new ArgumentException("The path is empty.", nameof(path));
            if (!Directory.Exists(path)) throw new ArgumentException("The directory name '" + path + "' does not exist.", nameof(path));
        }

        public string Path
        {
            get => _path;
            set
            {
                value ??= "";
                if (value == _path) return;
                if (value.Length > 0) Check(value);
                _path = value;
                if (_on) Restart();
            }
        }

        public string Filter
        {
            get => _filters.Count == 0 ? "*" : _filters[0];
            set { _filters.Clear(); _filters.Add(value); }
        }

        public Collection<string> Filters => _filters;
        public NotifyFilters NotifyFilter { get; set; } = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName;
        public bool IncludeSubdirectories { get; set; }
        public int InternalBufferSize { get; set; } = 8192;
        public ISynchronizeInvoke SynchronizingObject { get; set; }

        public bool EnableRaisingEvents
        {
            get => _on;
            set
            {
                if (_on == value) return;
                if (_disposed) throw new ObjectDisposedException(GetType().Name);
                if (_starting || _path.Length == 0 && value == false) { _on = value; return; }
                if (value) { Check(_path); _on = true; Restart(); }
                else { _on = false; Stop(); }
            }
        }

        public event FileSystemEventHandler Changed, Created, Deleted;
        public event RenamedEventHandler Renamed;
        public event ErrorEventHandler Error;

        protected void OnChanged(FileSystemEventArgs e) => Changed?.Invoke(this, e);
        protected void OnCreated(FileSystemEventArgs e) => Created?.Invoke(this, e);
        protected void OnDeleted(FileSystemEventArgs e) => Deleted?.Invoke(this, e);
        protected void OnRenamed(RenamedEventArgs e) => Renamed?.Invoke(this, e);
        protected void OnError(ErrorEventArgs e) => Error?.Invoke(this, e);

        public void BeginInit() { _starting = true; }
        public void EndInit() { _starting = false; if (_on && _path.Length > 0) Restart(); }

        void Restart()
        {
            lock (_lock)
            {
                _last = Look();
                _timer ??= new Timer(static w => ((FileSystemWatcher)w).Again(), this, Timeout.Infinite, Timeout.Infinite);
                _timer.Change(Pause(), Timeout.Infinite);
            }
        }

        // Looking takes a fiftieth of the time at most.
        int Pause() => (int)Math.Clamp(_took * 50, _last.Count > 1000 ? EveryMany : Every, AtMost);

        void Stop() { lock (_lock) { _timer?.Dispose(); _timer = null; _last = null; } }

        Dictionary<string, Seen> Look()
        {
            var all = new Dictionary<string, Seen>();
            long start = Environment.TickCount64;
            Into(all, _path, "");
            _took = Environment.TickCount64 - start;
            return all;
        }

        void Into(Dictionary<string, Seen> all, string folder, string prefix)
        {
            string[] files, folders;
            try { files = Directory.GetFiles(folder); folders = Directory.GetDirectories(folder); }
            catch (IOException) { return; } // it has gone
            bool sizes = (NotifyFilter & NotifyFilters.Size) != 0;
            foreach (string f in files)
                all[prefix + IO.Path.GetFileName(f)] = new Seen(false, File.GetLastWriteTimeUtc(f).Ticks, sizes ? new FileInfo(f).Length : 0);
            foreach (string d in folders)
            {
                string name = prefix + IO.Path.GetFileName(d);
                all[name] = new Seen(true, 0, 0);
                if (IncludeSubdirectories) Into(all, d, name + IO.Path.DirectorySeparatorChar);
            }
        }

        void Again()
        {
            List<FileSystemEventArgs> news;
            lock (_lock)
            {
                if (_timer == null || _last == null) return;
                var now = Look();
                news = Compare(_last, now);
                _last = now;
            }
            try { foreach (var e in news) Tell(e); }
            catch (Exception x) { OnError(new ErrorEventArgs(x)); }
            lock (_lock) _timer?.Change(Pause(), Timeout.Infinite);
        }

        List<FileSystemEventArgs> Compare(Dictionary<string, Seen> was, Dictionary<string, Seen> now)
        {
            var news = new List<FileSystemEventArgs>();
            var gone = new List<string>();
            foreach (var (name, seen) in was)
                if (!now.TryGetValue(name, out var s) || s.Folder != seen.Folder) gone.Add(name);
                else if (!s.Same(seen) && (NotifyFilter & (NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes | NotifyFilters.CreationTime | NotifyFilters.LastAccess)) != 0)
                    news.Add(new FileSystemEventArgs(WatcherChangeTypes.Changed, _path, name));
            foreach (var (name, seen) in now)
            {
                if (was.TryGetValue(name, out var s) && s.Folder == seen.Folder) continue;
                // the same contents under another name in the same folder: it was renamed
                string old = seen.Folder ? null : gone.Find(g => was[g].Same(seen) && IO.Path.GetDirectoryName(g) == IO.Path.GetDirectoryName(name));
                if (old != null) { gone.Remove(old); news.Add(new RenamedEventArgs(WatcherChangeTypes.Renamed, _path, name, old)); }
                else news.Add(new FileSystemEventArgs(WatcherChangeTypes.Created, _path, name));
            }
            foreach (string name in gone) news.Add(new FileSystemEventArgs(WatcherChangeTypes.Deleted, _path, name));
            return news;
        }

        bool Wanted(string name)
        {
            if (_filters.Count == 0) return true;
            string file = IO.Path.GetFileName(name);
            foreach (string f in _filters)
                if (Enumeration.FileSystemName.MatchesSimpleExpression(f, file, !OperatingSystem.IsLinux())) return true;
            return false;
        }

        void Tell(FileSystemEventArgs e)
        {
            var renamed = e as RenamedEventArgs;
            if (!Wanted(e.Name) && (renamed == null || !Wanted(renamed.OldName))) return;
            if (SynchronizingObject is { InvokeRequired: true } other) other.BeginInvoke((Action)(() => Raise(e)), null);
            else Raise(e);
        }

        void Raise(FileSystemEventArgs e)
        {
            switch (e.ChangeType)
            {
                case WatcherChangeTypes.Created: OnCreated(e); break;
                case WatcherChangeTypes.Deleted: OnDeleted(e); break;
                case WatcherChangeTypes.Changed: OnChanged(e); break;
                case WatcherChangeTypes.Renamed: OnRenamed((RenamedEventArgs)e); break;
            }
        }

        public WaitForChangedResult WaitForChanged(WatcherChangeTypes changeType) => WaitForChanged(changeType, Timeout.Infinite);
        public WaitForChangedResult WaitForChanged(WatcherChangeTypes changeType, TimeSpan timeout) => WaitForChanged(changeType, (int)timeout.TotalMilliseconds);
        public WaitForChangedResult WaitForChanged(WatcherChangeTypes changeType, int timeout)
        {
            Check(_path);
            var was = Look();
            long until = timeout < 0 ? long.MaxValue : Environment.TickCount64 + timeout;
            while (true)
            {
                long left = until - Environment.TickCount64;
                if (left <= 0) return new WaitForChangedResult { TimedOut = true };
                Thread.Sleep((int)Math.Min(left, 250));
                var now = Look();
                foreach (var e in Compare(was, now))
                    if ((e.ChangeType & changeType) != 0 && Wanted(e.Name))
                        return new WaitForChangedResult { ChangeType = e.ChangeType, Name = e.Name, OldName = (e as RenamedEventArgs)?.OldName };
                was = now;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _on = false; Stop(); }
            _disposed = true;
            base.Dispose(disposing);
        }

        /// <summary>"" and "*.*" both mean every file.</summary>
        sealed class NormalizedFilters : Collection<string>
        {
            protected override void InsertItem(int index, string item) => base.InsertItem(index, string.IsNullOrEmpty(item) || item == "*.*" ? "*" : item);
            protected override void SetItem(int index, string item) => base.SetItem(index, string.IsNullOrEmpty(item) || item == "*.*" ? "*" : item);
        }
    }
}
