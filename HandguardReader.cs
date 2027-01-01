using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace CClampGrip
{
    // SPT 5.0.1 Windows stores the serialized file first, in an uncompressed
    // UnityFS data block. Read just that file, without loading a prefab or textures.
    internal static class HandguardReader
    {
        internal const string RelativePath = "Windows/assets/content/items/mods/handguards/handguard_ak_magpul_zhukov_u_fde.bundle";
        internal sealed record Pose(Vector3 Palm, Quaternion[] Rotations);
        readonly record struct Entry(int Type, ReadOnlyMemory<byte> Bytes)
        {
            public int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(Bytes.Span[at..]);
            public long Id(int at) => BinaryPrimitives.ReadInt64LittleEndian(Bytes.Span[at..]);
            public float Float(int at) => BinaryPrimitives.ReadSingleLittleEndian(Bytes.Span[at..]);
            public string Name(int at) => Encoding.UTF8.GetString(Bytes.Span.Slice(at + 4, Int(at)));
            public Quaternion Rotation()
            {
                var q = new Quaternion(Float(12), Float(16), Float(20), Float(24));
                Require(Math.Abs(q.LengthSquared() - 1f) < .001f, "Invalid joint rotation");
                return q;
            }
        }

        static void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidDataException(detail);
        }

        static byte[] ReadCab(string path)
        {
            using var file = File.OpenRead(path);
            using var r = new BinaryReader(file);
            int BigInt() => BinaryPrimitives.ReverseEndianness(r.ReadInt32());
            void SkipString()
            {
                for (int i = 0; i < 128; i++) if (r.ReadByte() == 0) return;
                throw new InvalidDataException("Invalid UnityFS header");
            }
            Require(r.ReadBytes(8).AsSpan().SequenceEqual("UnityFS\0"u8) && BigInt() == 8, "Unexpected bundle format");
            SkipString();
            SkipString();
            file.Position += 8;
            int directorySize = BigInt();
            BigInt();
            int flags = BigInt();
            Require(directorySize > 0 && directorySize < file.Length && (flags & 0x80) == 0, "Invalid bundle directory");
            long start = ((file.Position + 15) & ~15L) + directorySize;
            if ((flags & 0x200) != 0) start = (start + 15) & ~15L;
            file.Position = start + 8;
            Require(BigInt() == 23, "Expected uncompressed serialized file v23");
            file.Position = start + 24;
            long length = BinaryPrimitives.ReverseEndianness(r.ReadInt64());
            Require(length >= 48 && length <= 2_000_000 && start + length <= file.Length, "Invalid serialized file length");
            file.Position = start;
            return r.ReadBytes((int)length);
        }

        static Dictionary<long, Entry> ReadObjects(byte[] cab)
        {
            using var stream = new MemoryStream(cab, false);
            using var r = new BinaryReader(stream);
            int data = checked((int)BinaryPrimitives.ReadInt64BigEndian(cab.AsSpan(32)));
            Require(data >= 48 && data < cab.Length && cab[16] == 0, "Invalid serialized data offset");
            stream.Position = 48;
            while (r.ReadByte() != 0) { } // engine version
            stream.Position += 4; // platform
            bool trees = r.ReadBoolean();
            int types = r.ReadInt32();
            Require(types > 0 && types <= 256, "Invalid type table");
            var classes = new int[types];
            for (int i = 0; i < types; i++)
            {
                classes[i] = r.ReadInt32();
                stream.Position += 3 + 16 + (classes[i] == 114 ? 16 : 0);
                if (!trees) continue;
                stream.Position += 16;
                int treeSize = r.ReadInt32();
                Require(treeSize >= 0 && treeSize <= data, "Invalid type tree");
                stream.Position += treeSize;
                int deps = r.ReadInt32();
                Require(deps >= 0 && deps <= data / 4, "Invalid dependencies");
                stream.Position += deps * 4;
            }

            var table = new Dictionary<long, Entry>();
            int count = r.ReadInt32();
            Require(count > 0 && count <= (data - stream.Position) / 24, "Invalid object table");
            for (int i = 0; i < count; i++)
            {
                stream.Position = (stream.Position + 3) & ~3L;
                long id = r.ReadInt64();
                int at = checked(data + (int)r.ReadInt64());
                int size = r.ReadInt32();
                int type = classes[r.ReadInt32()];
                Require(at >= data && size >= 0 && size <= cab.Length - at, "Invalid object range");
                table.Add(id, new Entry(type, cab.AsMemory(at, size)));
            }
            return table;
        }

        internal static Pose Read(string streamingAssets)
        {
            var objects = ReadObjects(ReadCab(Path.Combine(streamingAssets, RelativePath)));
            var script = objects.Single(x => x.Value.Type == 115 && x.Value.Name(0) == "GripPose").Key;
            // MonoBehaviour with the GripPose script, EHand.Left and EGripType.Common.
            var grip = objects.Values.Single(x => x.Type == 114 && x.Id(20) == script &&
                x.Int(36) == 0 && x.Int(40) == 0);
            var palm = objects.Values.Single(x => x.Type == 4 && x.Id(4) == grip.Id(4));
            string BoneName(Entry transform)
            {
                var obj = objects[transform.Id(4)];
                Require(obj.Type == 1, "Missing joint GameObject");
                return obj.Name(checked(8 + obj.Int(0) * 12));
            }
            Require(BoneName(palm) == "Base HumanLPalm", "Unexpected left palm");
            var position = new Vector3(palm.Float(28), palm.Float(32), palm.Float(36));
            Require(position.LengthSquared() < 1f, "Invalid palm position");
            var rotations = new Quaternion[16];
            rotations[0] = palm.Rotation();
            for (int digit = 1; digit <= 5; digit++)
            {
                var parent = palm;
                for (int segment = 1; segment <= 3; segment++)
                {
                    int children = parent.Int(52);
                    Require(children >= 1 && children <= 16, "Invalid joint hierarchy");
                    string expected = $"Base HumanLDigit{digit}{segment}";
                    var joint = Enumerable.Range(0, children).Select(i => objects[parent.Id(60 + 12 * i)])
                        .Single(t => t.Type == 4 && (BoneName(t) == expected || BoneName(t) == expected + " 1"));
                    rotations[(digit - 1) * 3 + segment] = joint.Rotation();
                    parent = joint;
                }
            }
            return new Pose(position, rotations);
        }
    }
}
