using System.Runtime.CompilerServices;

namespace Gi;

internal struct TimedEntry
{
    public int Slot;
    public int Next;
}

internal struct ScheduleRecord
{
    public int Slot;
    public int FadeStart;
    public int FadeTicks;
    public int ExpireAt;
    public byte Timed;
    public sbyte FadeFrom;
    public sbyte FadeTo;
}

public static unsafe partial class World
{
    private const byte Fading = 1;
    private const byte Expiring = 2;

    [MethodImpl(Jit.Hot)]
    public static int Tick(byte world)
    {
        fixed (GiRoot* root = &Runtime.Root) return Tick(root, world);
    }
    [MethodImpl(Jit.Hot)]
    internal static int Tick(GiRoot* root, byte world)
    {
        var w = GetContext(root, world);
        return w == null ? 0 : w->Tick;
    }

    [MethodImpl(Jit.Hot)]
    public static WriteStatus Fade(byte world, SourceId source, sbyte gain, int ticks)
    {
        if (!TrySource(world, source, out var w, out var s, out var i)) return WriteStatus.StaleSource;

        WriteFade(w, s, i, gain, ticks);
        return WriteStatus.Applied;
    }

    [MethodImpl(Jit.Hot)]
    public static WriteStatus Expire(byte world, SourceId source, int ticks)
    {
        if (!TrySource(world, source, out var w, out var s, out var i)) return WriteStatus.StaleSource;

        WriteExpire(w, s, i, ticks);
        return WriteStatus.Applied;
    }

    [MethodImpl(Jit.Hot)]
    public static bool TryGetSchedule(
        byte world,
        SourceId source,
        out sbyte gain,
        out sbyte fadeFrom,
        out sbyte fadeTo,
        out int fadeTicks,
        out int fadeTicksLeft,
        out int expireTicksLeft)
    {
        gain = 0;
        fadeFrom = 0;
        fadeTo = 0;
        fadeTicks = 0;
        fadeTicksLeft = 0;
        expireTicksLeft = 0;
        if (!TrySource(world, source, out var w, out var s, out var i)) return false;

        var now = w->Tick;
        var timed = s->Timed.Pointer[i];
        var expiring = (timed & Expiring) != 0;
        var fading = (timed & Fading) != 0 && NextStep(s, i, now, out _);
        if (!fading && !expiring) return false;

        gain = (sbyte)s->Gain[i];
        if (fading)
        {
            fadeFrom = s->FadeFrom.Pointer[i];
            fadeTo = s->FadeTo.Pointer[i];
            fadeTicks = s->FadeTicks.Pointer[i];
            fadeTicksLeft = s->FadeStart.Pointer[i] + fadeTicks - now;
        }

        if (expiring) expireTicksLeft = s->ExpireAt.Pointer[i] - now;
        return true;
    }

    [MethodImpl(Jit.Hot)]
    private static void WriteFade(WorldCtx* w, SourceColumns* s, int i, sbyte gain, int ticks)
    {
        var target = (sbyte)Math.Clamp((int)gain, -MaxGain, MaxGain);
        var current = (sbyte)s->Gain[i];
        JournalSchedule(w, s, i);
        if (ticks <= 0 || target == current)
        {
            s->Timed.Pointer[i] &= unchecked((byte)~Fading);
            if (target != current)
            {
                BeforeWrite(w, s, i);
                s->Gain[i] = (byte)target;
                MarkChanged(w, s, i);
            }
        }
        else
        {
            s->FadeFrom.Pointer[i] = current;
            s->FadeTo.Pointer[i] = target;
            s->FadeStart.Pointer[i] = w->Tick;
            s->FadeTicks.Pointer[i] = ticks;
            s->Timed.Pointer[i] |= Fading;
        }

        Schedule(w, s, i);
    }

    [MethodImpl(Jit.Hot)]
    private static void WriteExpire(WorldCtx* w, SourceColumns* s, int i, int ticks)
    {
        JournalSchedule(w, s, i);
        if (ticks <= 0)
        {
            s->Timed.Pointer[i] &= unchecked((byte)~Expiring);
        }
        else
        {
            s->ExpireAt.Pointer[i] = w->Tick + ticks;
            s->Timed.Pointer[i] |= Expiring;
        }

        Schedule(w, s, i);
    }
    [MethodImpl(Jit.Hot)]
    private static void WriteFade(GiRoot* root, WorldCtx* w, SourceColumns* s, int i, sbyte gain, int ticks)
    {
        var target = (sbyte)Math.Clamp((int)gain, -MaxGain, MaxGain);
        var current = (sbyte)s->Gain[i];
        JournalSchedule(root, w, s, i);
        if (ticks <= 0 || target == current)
        {
            s->Timed.Pointer[i] &= unchecked((byte)~Fading);
            if (target != current)
            {
                BeforeWrite(root, w, s, i);
                s->Gain[i] = (byte)target;
                MarkChanged(root, w, s, i);
            }
        }
        else
        {
            s->FadeFrom.Pointer[i] = current;
            s->FadeTo.Pointer[i] = target;
            s->FadeStart.Pointer[i] = w->Tick;
            s->FadeTicks.Pointer[i] = ticks;
            s->Timed.Pointer[i] |= Fading;
        }

        Schedule(root, w, s, i);
    }

    [MethodImpl(Jit.Hot)]
    private static void WriteExpire(GiRoot* root, WorldCtx* w, SourceColumns* s, int i, int ticks)
    {
        JournalSchedule(root, w, s, i);
        if (ticks <= 0)
        {
            s->Timed.Pointer[i] &= unchecked((byte)~Expiring);
        }
        else
        {
            s->ExpireAt.Pointer[i] = w->Tick + ticks;
            s->Timed.Pointer[i] |= Expiring;
        }

        Schedule(root, w, s, i);
    }

    [MethodImpl(Jit.Hot)]
    private static void Schedule(GiRoot* root, WorldCtx* w, SourceColumns* s, int slot)
    {
        if (!NextDue(s, slot, w->Tick, out var next)) return;

        var at = s->TimedAt.Pointer[slot];
        if (at != 0)
        {
            w->TimedList.Pointer[at - 1].Next = next;
            return;
        }

        var n = w->TimedList.Length;
        w->TimedList.Resize(root, n + 1);
        w->TimedList.Pointer[n] = new TimedEntry { Slot = slot, Next = next };
        s->TimedAt.Pointer[slot] = n + 1;
    }

    [MethodImpl(Jit.Hot)]
    private static void JournalSchedule(WorldCtx* w, SourceColumns* s, int slot)
    {
        if (w->Recording == 0 || s->SchedStamp.Pointer[slot] == w->RecordEpoch) return;

        s->SchedStamp.Pointer[slot] = w->RecordEpoch;
        var n = w->ScheduleJournal.Length;
        w->ScheduleJournal.Resize(n + 1);
        w->ScheduleJournal.Pointer[n] = new ScheduleRecord
        {
            Slot = slot,
            FadeStart = s->FadeStart.Pointer[slot],
            FadeTicks = s->FadeTicks.Pointer[slot],
            ExpireAt = s->ExpireAt.Pointer[slot],
            Timed = s->Timed.Pointer[slot],
            FadeFrom = s->FadeFrom.Pointer[slot],
            FadeTo = s->FadeTo.Pointer[slot]
        };
    }

    [MethodImpl(Jit.Hot)]
    private static void RestoreSchedules(WorldCtx* w, SourceColumns* s)
    {
        var records = w->ScheduleJournal.Pointer;
        for (var j = w->ScheduleJournal.Length - 1; j >= 0; j--)
        {
            var r = records + j;
            s->FadeStart.Pointer[r->Slot] = r->FadeStart;
            s->FadeTicks.Pointer[r->Slot] = r->FadeTicks;
            s->ExpireAt.Pointer[r->Slot] = r->ExpireAt;
            s->Timed.Pointer[r->Slot] = r->Timed;
            s->FadeFrom.Pointer[r->Slot] = r->FadeFrom;
            s->FadeTo.Pointer[r->Slot] = r->FadeTo;
        }

        w->ScheduleJournal.Resize(0);
    }

    [MethodImpl(Jit.Hot)]
    private static void ShiftSchedules(SourceColumns* s, int delta)
    {
        for (var i = 0; i < s->Count; i++)
        {
            if (s->Alive[i] == 0 || s->Timed.Pointer[i] == 0) continue;
            s->FadeStart.Pointer[i] += delta;
            s->ExpireAt.Pointer[i] += delta;
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void Schedule(WorldCtx* w, SourceColumns* s, int slot)
    {
        if (!NextDue(s, slot, w->Tick, out var next)) return;

        var at = s->TimedAt.Pointer[slot];
        if (at != 0)
        {
            w->TimedList.Pointer[at - 1].Next = next;
            return;
        }

        var n = w->TimedList.Length;
        w->TimedList.Resize(n + 1);
        w->TimedList.Pointer[n] = new TimedEntry { Slot = slot, Next = next };
        s->TimedAt.Pointer[slot] = n + 1;
    }

    [MethodImpl(Jit.Hot)]
    private static void Unlist(WorldCtx* w, SourceColumns* s, int index)
    {
        var list = w->TimedList.Pointer;
        var last = w->TimedList.Length - 1;
        s->TimedAt.Pointer[list[index].Slot] = 0;
        if (index != last)
        {
            list[index] = list[last];
            s->TimedAt.Pointer[list[index].Slot] = index + 1;
        }

        w->TimedList.Resize(last);
    }

    [MethodImpl(Jit.Hot)]
    private static void RebuildTimed(WorldCtx* w)
    {
        var s = &w->Sources;
        w->TimedList.Resize(0);
        for (var i = 0; i < s->Count; i++)
        {
            s->TimedAt.Pointer[i] = 0;
            if (s->Alive[i] == 0 || s->Timed.Pointer[i] == 0 || !NextDue(s, i, w->Tick, out var next)) continue;

            var n = w->TimedList.Length;
            w->TimedList.Resize(n + 1);
            w->TimedList.Pointer[n] = new TimedEntry { Slot = i, Next = next };
            s->TimedAt.Pointer[i] = n + 1;
        }
    }

    [MethodImpl(Jit.Hot)]
    private static bool NextDue(SourceColumns* s, int slot, int now, out int due)
    {
        due = 0;
        var found = false;
        var timed = s->Timed.Pointer[slot];
        if ((timed & Fading) != 0 && NextStep(s, slot, now, out var step))
        {
            due = step;
            found = true;
        }

        if ((timed & Expiring) != 0)
        {
            var at = s->ExpireAt.Pointer[slot];
            if (at - now <= 0) at = now + 1;
            if (!found || at - due < 0) due = at;
            found = true;
        }

        return found;
    }

    [MethodImpl(Jit.Hot)]
    private static bool NextStep(SourceColumns* s, int slot, int now, out int due)
    {
        due = 0;
        var ticks = s->FadeTicks.Pointer[slot];
        var elapsed = now - s->FadeStart.Pointer[slot];
        if (elapsed >= ticks) return false;

        var delta = Math.Abs(s->FadeTo.Pointer[slot] - s->FadeFrom.Pointer[slot]);
        var step = ((long)delta * Math.Max(elapsed, 0) + ticks / 2) / ticks;
        if (step >= delta) return false;

        var next = ((step + 1) * ticks - ticks / 2 + delta - 1) / delta;
        due = s->FadeStart.Pointer[slot] + (int)next;
        return true;
    }

    [MethodImpl(Jit.Inline)]
    private static sbyte FadeGain(SourceColumns* s, int slot, int now)
    {
        var from = s->FadeFrom.Pointer[slot];
        var to = s->FadeTo.Pointer[slot];
        var ticks = s->FadeTicks.Pointer[slot];
        var elapsed = Math.Clamp(now - s->FadeStart.Pointer[slot], 0, ticks);
        var delta = to - from;
        var step = (int)(((long)Math.Abs(delta) * elapsed + ticks / 2) / ticks);
        return (sbyte)(from + (delta < 0 ? -step : step));
    }

    [MethodImpl(Jit.Hot)]
    private static void SweepTimed(WorldCtx* w)
    {
        var s = &w->Sources;
        var now = w->Tick;
        w->TimedDue.Resize(0);
        var list = w->TimedList.Pointer;
        for (var i = 0; i < w->TimedList.Length; i++)
        {
            if (list[i].Next - now > 0) continue;

            var n = w->TimedDue.Length;
            w->TimedDue.Resize(n + 1);
            w->TimedDue.Pointer[n] = list[i].Slot;
        }

        var due = w->TimedDue.Pointer;
        var count = w->TimedDue.Length;
        SortSlots(due, count);
        for (var k = 0; k < count; k++)
        {
            var slot = due[k];
            var index = s->TimedAt.Pointer[slot] - 1;
            var timed = s->Timed.Pointer[slot];
            if (s->Alive[slot] == 0 || timed == 0)
            {
                Unlist(w, s, index);
                continue;
            }

            if ((timed & Expiring) != 0 && s->ExpireAt.Pointer[slot] - now <= 0)
            {
                BeforeWrite(w, s, slot);
                s->Alive[slot] = 0;
                if (s->GenFloor.Pointer[slot] != uint.MaxValue) s->Free.Push(slot);
                MarkChanged(w, s, slot);
                Unlist(w, s, index);
                continue;
            }

            if ((timed & Fading) != 0)
            {
                var gain = FadeGain(s, slot, now);
                if (gain != (sbyte)s->Gain[slot])
                {
                    BeforeWrite(w, s, slot);
                    s->Gain[slot] = (byte)gain;
                    MarkChanged(w, s, slot);
                }
            }

            if (NextDue(s, slot, now, out var next)) w->TimedList.Pointer[index].Next = next;
            else Unlist(w, s, index);
        }
    }
    [MethodImpl(Jit.Hot)]
    private static void SweepTimed(GiRoot* root, WorldCtx* w)
    {
        var s = &w->Sources;
        var now = w->Tick;
        w->TimedDue.Resize(root, 0);
        var list = w->TimedList.Pointer;
        for (var i = 0; i < w->TimedList.Length; i++)
        {
            if (list[i].Next - now > 0) continue;

            var n = w->TimedDue.Length;
            w->TimedDue.Resize(root, n + 1);
            w->TimedDue.Pointer[n] = list[i].Slot;
        }

        var due = w->TimedDue.Pointer;
        var count = w->TimedDue.Length;
        SortSlots(due, count);
        for (var k = 0; k < count; k++)
        {
            var slot = due[k];
            var index = s->TimedAt.Pointer[slot] - 1;
            var timed = s->Timed.Pointer[slot];
            if (s->Alive[slot] == 0 || timed == 0)
            {
                Unlist(root, w, s, index);
                continue;
            }

            if ((timed & Expiring) != 0 && s->ExpireAt.Pointer[slot] - now <= 0)
            {
                BeforeWrite(root, w, s, slot);
                s->Alive[slot] = 0;
                if (s->GenFloor.Pointer[slot] != uint.MaxValue) s->Free.Push(slot);
                MarkChanged(root, w, s, slot);
                Unlist(root, w, s, index);
                continue;
            }

            if ((timed & Fading) != 0)
            {
                var gain = FadeGain(s, slot, now);
                if (gain != (sbyte)s->Gain[slot])
                {
                    BeforeWrite(root, w, s, slot);
                    s->Gain[slot] = (byte)gain;
                    MarkChanged(root, w, s, slot);
                }
            }

            if (NextDue(s, slot, now, out var next)) w->TimedList.Pointer[index].Next = next;
            else Unlist(root, w, s, index);
        }
    }

    [MethodImpl(Jit.Hot)]
    private static void Unlist(GiRoot* root, WorldCtx* w, SourceColumns* s, int index)
    {
        var list = w->TimedList.Pointer;
        var last = w->TimedList.Length - 1;
        s->TimedAt.Pointer[list[index].Slot] = 0;
        if (index != last)
        {
            list[index] = list[last];
            s->TimedAt.Pointer[list[index].Slot] = index + 1;
        }

        w->TimedList.Resize(root, last);
    }

    [MethodImpl(Jit.Hot)]
    private static void JournalSchedule(GiRoot* root, WorldCtx* w, SourceColumns* s, int slot)
    {
        if (w->Recording == 0 || s->SchedStamp.Pointer[slot] == w->RecordEpoch) return;

        s->SchedStamp.Pointer[slot] = w->RecordEpoch;
        var n = w->ScheduleJournal.Length;
        w->ScheduleJournal.Resize(root, n + 1);
        w->ScheduleJournal.Pointer[n] = new ScheduleRecord
        {
            Slot = slot,
            FadeStart = s->FadeStart.Pointer[slot],
            FadeTicks = s->FadeTicks.Pointer[slot],
            ExpireAt = s->ExpireAt.Pointer[slot],
            Timed = s->Timed.Pointer[slot],
            FadeFrom = s->FadeFrom.Pointer[slot],
            FadeTo = s->FadeTo.Pointer[slot]
        };
    }

    [MethodImpl(Jit.Hot)]
    private static void SortSlots(int* slots, int count)
    {
        if (count <= InsertionLimit)
        {
            InsertionSort(slots, count);
            return;
        }

        for (var parent = (count >> 1) - 1; parent >= 0; parent--) SiftDown(slots, parent, count);
        for (var end = count - 1; end > 0; end--)
        {
            (slots[0], slots[end]) = (slots[end], slots[0]);
            SiftDown(slots, 0, end);
        }
    }

    private const int InsertionLimit = 16;

    [MethodImpl(Jit.Hot)]
    private static void InsertionSort(int* slots, int count)
    {
        for (var i = 1; i < count; i++)
        {
            var value = slots[i];
            var j = i - 1;
            while (j >= 0 && slots[j] > value)
            {
                slots[j + 1] = slots[j];
                j--;
            }

            slots[j + 1] = value;
        }
    }


    [MethodImpl(Jit.Hot)]
    private static void SiftDown(int* slots, int root, int count)
    {
        var value = slots[root];
        while (true)
        {
            var child = (root << 1) + 1;
            if (child >= count) break;

            if (child + 1 < count && slots[child + 1] > slots[child]) child++;
            if (slots[child] <= value) break;

            slots[root] = slots[child];
            root = child;
        }

        slots[root] = value;
    }
}
