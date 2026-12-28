using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ReWin
{
    public class Logger
    {
        private readonly object _sync = new object();
        private readonly List<LogLine> _lines = new List<LogLine>();
        private readonly string _logPath;
        private Action<LogLine> _sink;

        public Logger(string dir)
        {
            try
            {
                string folder = string.IsNullOrWhiteSpace(dir)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReWin", "logs")
                    : dir;
                Directory.CreateDirectory(folder);
                _logPath = Path.Combine(folder, string.Format("rewin-{0:yyyyMMdd-HHmmss}.log", DateTime.Now));
            }
            catch
            {
                _logPath = null;
            }
        }

        public string LogFilePath { get { return _logPath; } }

        public void SetSink(Action<LogLine> sink)
        {
            lock (_sync) { _sink = sink; }
        }

        public void Info(string msg) { Write(LogLevel.Info, msg); }
        public void Ok(string msg) { Write(LogLevel.Ok, msg); }
        public void Warn(string msg) { Write(LogLevel.Warn, msg); }
        public void Error(string msg) { Write(LogLevel.Error, msg); }

        public void Write(LogLevel level, string msg)
        {
            LogLine line = new LogLine { Time = DateTime.Now, Level = level, Text = msg ?? "" };
            Action<LogLine> sinkCopy;
            lock (_sync)
            {
                _lines.Add(line);
                sinkCopy = _sink;
                if (!string.IsNullOrEmpty(_logPath))
                {
                    try { File.AppendAllText(_logPath, line.Formatted + Environment.NewLine, Encoding.UTF8); }
                    catch { }
                }
            }
            if (sinkCopy != null)
            {
                try { sinkCopy(line); } catch { }
            }
        }

        public string DumpAll()
        {
            lock (_sync)
            {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < _lines.Count; i++) sb.AppendLine(_lines[i].Formatted);
                return sb.ToString();
            }
        }
    }
}
