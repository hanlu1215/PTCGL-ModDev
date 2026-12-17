using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace PTCGL.Core
{
    /// <summary>
    /// Collects strings that were requested by the game but have no zh-CN translation, so
    /// they can be exported after a game update and fed back into the translation workflow.
    /// Writes are coalesced and atomic (temp file + replace) to stay safe if the game exits
    /// abruptly.
    /// </summary>
    public sealed class UntranslatedCollector
    {
        private readonly string _file;
        private readonly object _sync = new object();
        private readonly Dictionary<string, string> _source = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, string> _pending = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public UntranslatedCollector(string file)
        {
            _file = file;
            LoadExisting();
        }

        public int Count
        {
            get
            {
                lock (_sync)
                {
                    return _source.Count;
                }
            }
        }

        public bool HasPending => !_pending.IsEmpty;

        private void LoadExisting()
        {
            try
            {
                if (!File.Exists(_file))
                {
                    return;
                }

                var existing = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(_file, Encoding.UTF8));
                if (existing != null)
                {
                    foreach (var kv in existing)
                    {
                        _source[kv.Key] = kv.Value;
                    }
                }
            }
            catch
            {
                // A corrupt diagnostics file must never prevent the mod from loading.
            }
        }

        public void Record(string key, string englishText)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            var normalized = key.Trim().ToLowerInvariant();
            lock (_sync)
            {
                if (_source.ContainsKey(normalized))
                {
                    return;
                }
            }

            _pending.TryAdd(normalized, englishText ?? string.Empty);
        }

        public void Flush()
        {
            try
            {
                lock (_sync)
                {
                    if (_pending.IsEmpty)
                    {
                        return;
                    }

                    foreach (var kv in _pending)
                    {
                        _source[kv.Key] = kv.Value;
                    }
                    _pending.Clear();

                    Directory.CreateDirectory(Path.GetDirectoryName(_file));
                    var temp = _file + ".tmp";
                    File.WriteAllText(temp, JsonConvert.SerializeObject(_source, Formatting.Indented), Encoding.UTF8);
                    if (File.Exists(_file))
                    {
                        File.Delete(_file);
                    }
                    File.Move(temp, _file);
                }
            }
            catch
            {
                // Diagnostics must never crash gameplay.
            }
        }
    }
}
