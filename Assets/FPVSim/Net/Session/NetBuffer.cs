using System;
using System.Text;
using UnityEngine;

namespace FPVSim.Net
{
    /// <summary>Little-endian message writer (reused, no garbage per message).</summary>
    public sealed class NetWriter
    {
        byte[] buf = new byte[256];
        public int Length { get; private set; }
        public byte[] Buffer => buf;

        public NetWriter Reset() { Length = 0; return this; }

        void Need(int n) { if (Length + n > buf.Length) Array.Resize(ref buf, Math.Max(buf.Length * 2, Length + n)); }

        public NetWriter Byte(byte v) { Need(1); buf[Length++] = v; return this; }
        public NetWriter Bool(bool v) => Byte(v ? (byte)1 : (byte)0);
        public NetWriter UShort(ushort v) { Need(2); buf[Length++] = (byte)v; buf[Length++] = (byte)(v >> 8); return this; }
        public NetWriter Int(int v) { Need(4); for (int i = 0; i < 4; i++) buf[Length++] = (byte)(v >> (8 * i)); return this; }
        public NetWriter Float(float v) => Int(BitConverter.SingleToInt32Bits(v));
        public NetWriter Vec(Vector3 v) => Float(v.x).Float(v.y).Float(v.z);
        public NetWriter Rot(Quaternion q) => Float(q.x).Float(q.y).Float(q.z).Float(q.w);
        /// <summary>A rotation in 8 bytes (4 x 16 bit, ~0.003° steps - far finer than anyone can see on a quad).</summary>
        public NetWriter RotQ(Quaternion q) => S16(q.x).S16(q.y).S16(q.z).S16(q.w);
        NetWriter S16(float v) => UShort((ushort)(short)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * 32767f));
        /// <summary>A vector in 6 bytes (half floats: plenty for a velocity).</summary>
        public NetWriter VecH(Vector3 v) => UShort(Mathf.FloatToHalf(v.x)).UShort(Mathf.FloatToHalf(v.y)).UShort(Mathf.FloatToHalf(v.z));
        public NetWriter Str(string s)
        {
            var b = Encoding.UTF8.GetBytes(s ?? "");
            int n = Math.Min(b.Length, 255);
            Byte((byte)n); Need(n); System.Buffer.BlockCopy(b, 0, buf, Length, n); Length += n; return this;
        }
        public NetWriter Bytes(byte[] src, int off, int n)
        {
            UShort((ushort)n); Need(n); System.Buffer.BlockCopy(src, off, buf, Length, n); Length += n; return this;
        }
    }

    /// <summary>Reads what NetWriter wrote; out-of-range reads give zero instead of throwing.</summary>
    public sealed class NetReader
    {
        byte[] buf; int pos, end;
        public void Set(byte[] b, int off, int len) { buf = b; pos = off; end = off + len; }
        public bool Ok => pos <= end;
        public int Left => end - pos;

        public byte Byte() { if (pos < end) return buf[pos++]; pos++; return 0; }
        public bool Bool() => Byte() != 0;
        public ushort UShort() { int a = Byte(), b = Byte(); return (ushort)(a | (b << 8)); }
        public int Int() { int v = 0; for (int i = 0; i < 4; i++) v |= Byte() << (8 * i); return v; }
        public float Float() => BitConverter.Int32BitsToSingle(Int());
        public Vector3 Vec() => new Vector3(Float(), Float(), Float());
        public Quaternion Rot()
        {
            var q = new Quaternion(Float(), Float(), Float(), Float());
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return m > 1e-4f ? new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m) : Quaternion.identity;
        }
        public Quaternion RotQ()
        {
            float x = (short)UShort() / 32767f, y = (short)UShort() / 32767f, z = (short)UShort() / 32767f, w = (short)UShort() / 32767f;
            float m = Mathf.Sqrt(x * x + y * y + z * z + w * w);
            return m > 1e-4f ? new Quaternion(x / m, y / m, z / m, w / m) : Quaternion.identity;
        }
        public Vector3 VecH() => new Vector3(Mathf.HalfToFloat(UShort()), Mathf.HalfToFloat(UShort()), Mathf.HalfToFloat(UShort()));
        public string Str()
        {
            int n = Byte();
            if (pos + n > end) { pos = end + 1; return ""; }
            var s = Encoding.UTF8.GetString(buf, pos, n); pos += n; return s;
        }
        public byte[] Bytes()
        {
            int n = UShort();
            if (pos + n > end) { pos = end + 1; return Array.Empty<byte>(); }
            var b = new byte[n]; System.Buffer.BlockCopy(buf, pos, b, 0, n); pos += n; return b;
        }
    }
}
