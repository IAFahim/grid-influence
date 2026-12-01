#if NET
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Text;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Gi.Entities.Tests
{
    public sealed unsafe class GiBurstVectorOpTests
    {
        private const int LanesPerSample = 8;
        private const int UlongsPerResult = 4;

        private static readonly string[] OpNames =
        {
            "int a != b (known Burst trap)", "int a == b", "int EqualsAll", "int a != zero (known Burst trap)", "int EqualsAny", "int Equals mask", "ones complement of Equals (known Burst trap)",
            "int LessThan", "int GreaterThanOrEqual", "int LessThanOrEqual", "int ConditionalSelect", "int AndNot", "int Max", "int Min", "int Abs",
            "int >> 3 arithmetic", "int << 5", "long >> 63 arithmetic", "long >> 40 arithmetic", "short Max", "short Min", "short Equals mask",
            "short Widen lower", "short Widen upper", "sbyte Widen lower", "int Narrow to short", "long Narrow to int", "int Sum", "long Sum",
            "int to float", "float to int", "float Floor", "float Floor to int", "short ExtractMostSignificantBits", "byte ExtractMostSignificantBits",
            "Avx2 PackSignedSaturate", "Avx2 Permute4x64", "128 short Shuffle", "128 int Max", "128 int Equals", "128 int EqualsAll",
            "128 long Narrow to int", "128 short Widen lower", "128 int >> 7 arithmetic", "long a != b (known Burst trap)", "short a != zero (known Burst trap)", "byte a != b (known Burst trap)",
            "a ^ b then != zero (known Burst trap)", "long Equals mask", "long LessThan",
        };

        [BurstCompile(CompileSynchronously = true)]
        private struct OpsUnderBurst : IJob
        {
            [ReadOnly] public NativeArray<int> Inputs;
            public NativeArray<ulong> Results;
            public NativeArray<int> RanWithoutBurst;

            public void Execute()
            {
                VectorOpTable.Evaluate((int*)Inputs.GetUnsafeReadOnlyPtr(), Inputs.Length / (2 * LanesPerSample), (ulong*)Results.GetUnsafePtr());
                var withoutBurst = 0;
                MarkWithoutBurst(ref withoutBurst);
                RanWithoutBurst[0] = withoutBurst;
            }

            [BurstDiscard]
            private static void MarkWithoutBurst(ref int withoutBurst)
            {
                withoutBurst = 1;
            }
        }

        private static class VectorOpTable
        {
            public static int OpCount => 50;

            public static void Evaluate(int* inputs, int samples, ulong* results)
            {
                for (var s = 0; s < samples; s++)
                {
                    var a = Vector256.Load(inputs + s * 2 * LanesPerSample);
                    var b = Vector256.Load(inputs + s * 2 * LanesPerSample + LanesPerSample);
                    var row = results + s * OpCount * UlongsPerResult;
                    EvaluateOne(a, b, row);
                }
            }

            private static void Put(ulong* row, int op, Vector256<int> value)
            {
                value.AsUInt64().Store(row + op * UlongsPerResult);
            }

            private static void Put(ulong* row, int op, bool value)
            {
                Put(row, op, Vector256.Create(value ? 1 : 0));
            }

            private static void Put(ulong* row, int op, Vector128<int> value)
            {
                Put(row, op, Vector256.Create(value, Vector128<int>.Zero));
            }

            private static void EvaluateOne(Vector256<int> a, Vector256<int> b, ulong* row)
            {
                var zero = Vector256<int>.Zero;
                Put(row, 0, a != b);
                Put(row, 1, a == b);
                Put(row, 2, Vector256.EqualsAll(a, b));
                Put(row, 3, a != zero);
                Put(row, 4, Vector256.EqualsAny(a, b));
                Put(row, 5, Vector256.Equals(a, b));
                Put(row, 6, ~Vector256.Equals(a, b));
                Put(row, 7, Vector256.LessThan(a, b));
                Put(row, 8, Vector256.GreaterThanOrEqual(a, b));
                Put(row, 9, Vector256.LessThanOrEqual(a, b));
                Put(row, 10, Vector256.ConditionalSelect(Vector256.LessThan(a, b), a, b));
                Put(row, 11, Vector256.AndNot(a, b));
                Put(row, 12, Vector256.Max(a, b));
                Put(row, 13, Vector256.Min(a, b));
                Put(row, 14, Vector256.Abs(a));
                Put(row, 15, Vector256.ShiftRightArithmetic(a, 3));
                Put(row, 16, Vector256.ShiftLeft(a, 5));
                var la = a.AsInt64();
                var lb = b.AsInt64();
                Put(row, 17, Vector256.ShiftRightArithmetic(la, 63).AsInt32());
                Put(row, 18, Vector256.ShiftRightArithmetic(la, 40).AsInt32());
                var sa = a.AsInt16();
                var sb = b.AsInt16();
                Put(row, 19, Vector256.Max(sa, sb).AsInt32());
                Put(row, 20, Vector256.Min(sa, sb).AsInt32());
                Put(row, 21, Vector256.Equals(sa, sb).AsInt32());
                var (wideLower, wideUpper) = Vector256.Widen(sa);
                Put(row, 22, wideLower);
                Put(row, 23, wideUpper);
                Put(row, 24, Vector256.Widen(a.AsSByte()).Item1.AsInt32());
                Put(row, 25, Vector256.Narrow(a, b).AsInt32());
                Put(row, 26, Vector256.Narrow(la, lb));
                Put(row, 27, Vector256.Create(Vector256.Sum(a)));
                Put(row, 28, Vector256.Create(Vector256.Sum(la)).AsInt32());
                Put(row, 29, Vector256.ConvertToSingle(a).AsInt32());
                var fa = Vector256.ConvertToSingle(a) * Vector256.Create(0.37f);
                Put(row, 30, Vector256.ConvertToInt32(fa));
                Put(row, 31, Vector256.Floor(fa).AsInt32());
                Put(row, 32, Vector256.ConvertToInt32(Vector256.Floor(fa)));
                Put(row, 33, Vector256.Create((int)sa.ExtractMostSignificantBits()));
                Put(row, 34, Vector256.Create((int)a.AsByte().ExtractMostSignificantBits()));
                if (Avx2.IsSupported)
                {
                    Put(row, 35, Avx2.PackSignedSaturate(a, b).AsInt32());
                    Put(row, 36, Avx2.Permute4x64(la, 0b11011000).AsInt32());
                }

                var a128 = a.GetLower();
                var b128 = b.GetLower();
                Put(row, 37, Vector128.Shuffle(a128.AsInt16(), Vector128.Create((short)7, 6, 5, 4, 3, 2, 1, 0)).AsInt32());
                Put(row, 38, Vector128.Max(a128, b128));
                Put(row, 39, Vector128.Equals(a128, b128));
                Put(row, 40, Vector128.EqualsAll(a128, b128));
                Put(row, 41, Vector128.Narrow(a128.AsInt64(), b128.AsInt64()));
                Put(row, 42, Vector128.Widen(a128.AsInt16()).Item1);
                Put(row, 43, Vector128.ShiftRightArithmetic(a128, 7));
                Put(row, 44, la != lb);
                Put(row, 45, sa != Vector256<short>.Zero);
                Put(row, 46, a.AsByte() != b.AsByte());
                Put(row, 47, (a ^ b) != zero);
                Put(row, 48, Vector256.Equals(la, lb).AsInt32());
                Put(row, 49, Vector256.LessThan(la, lb).AsInt32());
            }
        }

        private static int[] Samples()
        {
            var lanes = new[]
            {
                new[] { 0, 0, 0, 0, 0, 0, 0, 0 },
                new[] { 0, 0, 0, 0, 0, 0, 0, 5 },
                new[] { 7, 0, 0, 0, 0, 0, 0, 0 },
                new[] { -1, -1, -1, -1, -1, -1, -1, -1 },
                new[] { int.MinValue, int.MaxValue, 0, -1, 1, 32767, -32768, 65536 },
                new[] { 40000, -40000, 32768, -32769, 1 << 30, -(1 << 30), 255, -256 },
                new[] { 1, 2, 3, 4, 5, 6, 7, 8 },
                new[] { 0, 0, 0, 1 << 20, 0, 0, 0, 0 },
            };
            var samples = new int[lanes.Length * lanes.Length * 2 * LanesPerSample];
            var at = 0;
            foreach (var first in lanes)
            foreach (var second in lanes)
            {
                for (var i = 0; i < LanesPerSample; i++) samples[at++] = first[i];
                for (var i = 0; i < LanesPerSample; i++) samples[at++] = second[i];
            }

            return samples;
        }

        [Test]
        public void EveryVectorOpGiUsesGivesTheSameBitsUnderBurstAsUnderTheJit()
        {
            if (!Vector256.IsHardwareAccelerated) Assert.Ignore("this host has no 256-bit vectors");
            var samples = Samples();
            var sampleCount = samples.Length / (2 * LanesPerSample);
            var resultLength = sampleCount * VectorOpTable.OpCount * UlongsPerResult;
            var jit = new ulong[resultLength];
            fixed (int* inputs = samples)
            fixed (ulong* results = jit)
            {
                VectorOpTable.Evaluate(inputs, sampleCount, results);
            }

            using var inputArray = new NativeArray<int>(samples, Allocator.TempJob);
            using var burstResults = new NativeArray<ulong>(resultLength, Allocator.TempJob);
            using var ranWithoutBurst = new NativeArray<int>(1, Allocator.TempJob);
            new OpsUnderBurst { Inputs = inputArray, Results = burstResults, RanWithoutBurst = ranWithoutBurst }.Run();
            Assert.That(ranWithoutBurst[0], Is.EqualTo(0), "the probe job did not run as Burst code, so it proves nothing");

            var knownTraps = new StringBuilder();
            var disagreeing = new StringBuilder();
            for (var s = 0; s < sampleCount; s++)
            for (var op = 0; op < VectorOpTable.OpCount; op++)
            {
                var at = (s * VectorOpTable.OpCount + op) * UlongsPerResult;
                var same = true;
                for (var u = 0; u < UlongsPerResult; u++) same &= jit[at + u] == burstResults[at + u];
                if (same) continue;
                if (OpNames[op].EndsWith("(known Burst trap)"))
                {
                    if (knownTraps.ToString().IndexOf(OpNames[op]) < 0) knownTraps.Append(OpNames[op]).Append('\n');
                    continue;
                }

                disagreeing.Append(OpNames[op]).Append(" on sample ").Append(s).Append(": jit");
                for (var u = 0; u < UlongsPerResult; u++) disagreeing.Append(' ').Append(jit[at + u].ToString("x16"));
                disagreeing.Append(" burst");
                for (var u = 0; u < UlongsPerResult; u++) disagreeing.Append(' ').Append(burstResults[at + u].ToString("x16"));
                disagreeing.Append('\n');
            }

            UnityEngine.Debug.Log("GiBurstVectorOpTests: known Burst traps that still differ here (Gi avoids them, BurstTrapTests guards it):\n" + knownTraps);
            Assert.That(disagreeing.ToString(), Is.EqualTo(string.Empty));
        }
    }
}
#endif
