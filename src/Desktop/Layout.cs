using System;
using System.Linq;
using System.IO;
using Microsoft.Win32;
using System.Security.Principal;

namespace Kivo
{
    public static class Layout
    {
        const string Path = @"SYSTEM\CurrentControlSet\Control\Keyboard Layout";
        const string Map = "Scancode Map", Backup = "Kivo.Original.v1";
        // The only accepted baseline is an absent map. An explicit marker distinguishes it from missing backup data.
        const string Absent = "Kivo:v1:absent";
        public static byte[] Preset()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(0L);
                writer.Write(5);
                Pair(writer, 0xe05b, 0x0038);
                Pair(writer, 0x0038, 0xe05b);
                Pair(writer, 0xe05c, 0xe038);
                Pair(writer, 0xe038, 0xe01d);
                writer.Write(0);
                return stream.ToArray();
            }
        }
        static void Pair(BinaryWriter w, ushort source, ushort target)
        {
            w.Write(target);
            w.Write(source);
        }
        public enum Status { Default, Managed, Conflict, Interrupted }
        public static Status Inspect(object current, object backup)
        {
            if (current == null && backup == null) return Status.Default;
            if (!Equals(backup, Absent)) return Status.Conflict;
            if (current == null) return Status.Interrupted;
            var bytes = current as byte[];
            return bytes != null && bytes.SequenceEqual(Preset()) ? Status.Managed : Status.Conflict;
        }
        static Status Read(RegistryKey key)
        {
            return Inspect(key.GetValue(Map), key.GetValue(Backup));
        }
        public static Status Read()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(Path)) return Read(key);
        }
        internal static void Change(RegistryKey key, bool restore)
        {
            var before = Read(key);
            if (restore)
            {
                if (before != Status.Managed && before != Status.Interrupted) throw new InvalidOperationException();
                if (before == Status.Managed) key.DeleteValue(Map);
                key.DeleteValue(Backup);
            }
            else
            {
                if (before != Status.Default) throw new InvalidOperationException();
                key.SetValue(Backup, Absent, RegistryValueKind.String);
                key.Flush();
                if (Read(key) != Status.Interrupted) throw new InvalidOperationException();
                key.SetValue(Map, Preset(), RegistryValueKind.Binary);
            }
            key.Flush();
            if (Read(key) != (restore ? Status.Default : Status.Managed)) throw new IOException();
        }
        public static int Save(bool restore)
        {
            try
            {
                if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 2;
                using (var key = Registry.LocalMachine.OpenSubKey(Path, true)) Change(key, restore);
                return 0;
            }
            catch { return 1; }
        }
    }
}
