using System;
using System.Runtime.InteropServices;
using System.Text;

namespace TokenBar
{
    /// <summary>A thin wrapper over the SQLite that ships with Windows 10 and later.</summary>
    sealed class Database : IDisposable
    {
        const string Dll = "winsqlite3.dll";
        [DllImport(Dll)] static extern int sqlite3_open(byte[] path, out IntPtr db);
        [DllImport(Dll)] static extern int sqlite3_close(IntPtr db);
        [DllImport(Dll)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(Dll)] static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, IntPtr error);
        [DllImport(Dll)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr stmt, IntPtr tail);
        [DllImport(Dll)] static extern IntPtr sqlite3_errmsg(IntPtr db);

        readonly IntPtr db;

        public Database(string path)
        {
            if (sqlite3_open(Utf8(path), out db) != 0) throw Failure();
            sqlite3_busy_timeout(db, 5000);
        }

        public void Run(string sql)
        {
            if (sqlite3_exec(db, Utf8(sql), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != 0) throw Failure();
        }

        public Statement Prepare(string sql)
        {
            if (sqlite3_prepare_v2(db, Utf8(sql), -1, out var stmt, IntPtr.Zero) != 0) throw Failure();
            return new Statement(this, stmt);
        }

        public Exception Failure() => new InvalidOperationException("SQLite: " + Text(sqlite3_errmsg(db)));

        public void Dispose() => sqlite3_close(db);

        static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + "\0");

        static string Text(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            int n = 0;
            while (Marshal.ReadByte(p, n) != 0) n++;
            var bytes = new byte[n];
            Marshal.Copy(p, bytes, 0, n);
            return Encoding.UTF8.GetString(bytes);
        }

        public sealed class Statement : IDisposable
        {
            [DllImport(Dll)] static extern int sqlite3_finalize(IntPtr stmt);
            [DllImport(Dll)] static extern int sqlite3_reset(IntPtr stmt);
            [DllImport(Dll)] static extern int sqlite3_step(IntPtr stmt);
            [DllImport(Dll)] static extern int sqlite3_bind_text(IntPtr stmt, int i, byte[] text, int length, IntPtr destructor);
            [DllImport(Dll)] static extern int sqlite3_bind_int64(IntPtr stmt, int i, long value);
            [DllImport(Dll)] static extern int sqlite3_bind_double(IntPtr stmt, int i, double value);
            [DllImport(Dll)] static extern int sqlite3_bind_null(IntPtr stmt, int i);
            [DllImport(Dll)] static extern int sqlite3_column_type(IntPtr stmt, int i);
            [DllImport(Dll)] static extern long sqlite3_column_int64(IntPtr stmt, int i);
            [DllImport(Dll)] static extern double sqlite3_column_double(IntPtr stmt, int i);
            [DllImport(Dll)] static extern IntPtr sqlite3_column_text(IntPtr stmt, int i);

            static readonly IntPtr Transient = new IntPtr(-1);
            const int Row = 100, Done = 101, Null = 5;

            readonly Database owner;
            readonly IntPtr stmt;

            internal Statement(Database owner, IntPtr stmt) { this.owner = owner; this.stmt = stmt; }

            /// <summary>Clears the last run and binds the values to ?1, ?2, ...</summary>
            public Statement Bind(params object[] values)
            {
                sqlite3_reset(stmt);
                for (int i = 0; i < values.Length; i++)
                {
                    switch (values[i])
                    {
                        case null: sqlite3_bind_null(stmt, i + 1); break;
                        case string s: var b = Encoding.UTF8.GetBytes(s); sqlite3_bind_text(stmt, i + 1, b, b.Length, Transient); break;
                        case double d: sqlite3_bind_double(stmt, i + 1, d); break;
                        default: sqlite3_bind_int64(stmt, i + 1, Convert.ToInt64(values[i])); break;
                    }
                }
                return this;
            }

            public bool Next()
            {
                int code = sqlite3_step(stmt);
                if (code == Row) return true;
                if (code == Done) return false;
                throw owner.Failure();
            }

            public bool IsNull(int i) => sqlite3_column_type(stmt, i) == Null;
            public long Long(int i) => sqlite3_column_int64(stmt, i);
            public double Double(int i) => sqlite3_column_double(stmt, i);
            public string String(int i) => Text(sqlite3_column_text(stmt, i));
            public void Dispose() => sqlite3_finalize(stmt);
        }
    }
}
