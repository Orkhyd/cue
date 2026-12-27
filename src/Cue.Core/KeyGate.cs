namespace Cue.Core;

public enum KeyAction { Pass, Swallow, Accept, AcceptAndSend, Dismiss, Next, Previous, ReplayTabThenKey, Reply }

public sealed class KeyGate
{
    public const int Tab = 0x09, Esc = 0x1B, Enter = 0x0D, Up = 0x26, Down = 0x28, RightCtrl = 0xA3;
    public const long DoubleMs = 400, TapMs = 350;
    readonly Lock gate = new();
    int choices;
    bool offer, busy, tabDown, swallowUp, swallowEsc, swallowEnter, completion;
    long heldAt = -1, ctrlAt = -1;

    public bool Offer { get { lock (gate) return offer; } set { lock (gate) offer = value; } }
    public bool Busy { get { lock (gate) return busy; } set { lock (gate) busy = value; } }
    public bool Completion { set { lock (gate) completion = value; } }
    public int Choices { set { lock (gate) choices = value; } }
    public bool Holding { get { lock (gate) return heldAt >= 0; } }

    public KeyAction Key(int vk, bool down, bool modifiers, long now)
    {
        lock (gate)
        {
            if (vk == RightCtrl)
            {
                if (down) { if (ctrlAt < 0) ctrlAt = modifiers ? long.MinValue / 2 : now; return KeyAction.Pass; }
                bool tap = ctrlAt >= 0 && now - ctrlAt <= TapMs;
                ctrlAt = -1;
                return tap ? KeyAction.Reply : KeyAction.Pass;
            }
            if (down && ctrlAt >= 0) ctrlAt = long.MinValue / 2;
            if (vk == Tab)
            {
                if (!down) { tabDown = false; if (swallowUp) { swallowUp = false; return KeyAction.Swallow; } return KeyAction.Pass; }
                if (tabDown && swallowUp) return KeyAction.Swallow;
                tabDown = true;
                if (!offer || modifiers) return KeyAction.Pass;
                swallowUp = true;
                if (heldAt >= 0 && now - heldAt <= DoubleMs) { heldAt = -1; offer = false; return KeyAction.Accept; }
                heldAt = now;
                return KeyAction.Swallow;
            }
            if (vk == Esc && swallowEsc) { if (!down) swallowEsc = false; return KeyAction.Swallow; }
            if (vk == Enter && swallowEnter) { if (!down) swallowEnter = false; return KeyAction.Swallow; }
            if (!down) return KeyAction.Pass;
            if (heldAt >= 0) { heldAt = -1; offer = false; return KeyAction.ReplayTabThenKey; }
            if (vk == Enter && offer && completion && !modifiers) { offer = false; swallowEnter = true; return KeyAction.AcceptAndSend; }
            if (vk == Esc && (offer || busy)) { offer = busy = false; swallowEsc = true; return KeyAction.Dismiss; }
            if (offer && choices > 1 && !modifiers && vk is (Up or Down)) return vk == Down ? KeyAction.Next : KeyAction.Previous;
            return KeyAction.Pass;
        }
    }

    public bool Expired(long now)
    {
        lock (gate)
        {
            if (heldAt < 0 || now - heldAt <= DoubleMs) return false;
            heldAt = -1; offer = false;
            return true;
        }
    }
    public void MouseDown() { lock (gate) if (ctrlAt >= 0) ctrlAt = long.MinValue / 2; }
}
