using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace X3Pro
{
    public class MouseException : Exception { public MouseException(string m) : base(m) { } }
    /// <summary>The receiver is there but the mouse does not answer (sleeping / switched off).</summary>
    public class MouseAsleepException : MouseException { public MouseAsleepException() : base("The mouse is asleep or switched off. Move it to wake it.") { } }
    /// <summary>Several models share the same USB identity and store DPI differently: the user has to say which it is.</summary>
    public class PickModelException : MouseException
    {
        public readonly Caps[] Models;
        public PickModelException(string m, Caps[] models) : base(m) { Models = models; }
    }

    /// <summary>One way of talking to a mouse. Read must refuse anything it does not fully recognise.</summary>
    public abstract class Protocol
    {
        public Caps Caps;
        public abstract MouseState Read();
        /// <summary>Sends only what differs between the two states.</summary>
        public abstract void Push(MouseState now, MouseState want);
    }

    /// <summary>
    /// An open Attack Shark mouse. The brand uses unrelated electronics under one name, so every device is identified
    /// before anything else: the same command number can mean "set profile" on one model and "reset" on another.
    /// </summary>
    public sealed class Mouse : IDisposable
    {
        readonly IPort _port;
        readonly Protocol _protocol;
        public readonly bool Wireless;
        public Caps Caps { get { return _protocol.Caps; } }

        public Mouse(IPort port, Protocol protocol, bool wireless) { _port = port; _protocol = protocol; Wireless = wireless; }

        /// <summary>Where the app keeps its few small files: next to the exe on Windows, in the user's config folder on Linux.</summary>
        public static string DataDir = AppDomain.CurrentDomain.BaseDirectory;
        static string PickPath { get { return Path.Combine(DataDir, "model.txt"); } }
        /// <summary>The model picked by the user when USB cannot tell, or null.</summary>
        public static string Picked
        {
            get { return File.Exists(PickPath) ? File.ReadAllText(PickPath).Trim() : null; }
            set { if (value == null) File.Delete(PickPath); else File.WriteAllText(PickPath, value); }
        }

        /// <summary>Tries every connected Attack Shark device, cables first, and returns the first one that is recognised.</summary>
        public static Mouse Open()
        {
            var found = RongYuan.Find().Concat(Xenta.Find()).Concat(R6.Find()).OrderBy(c => c.Wireless).ToList();
            if (found.Count == 0) throw new MouseException("No Attack Shark mouse found. Plug in its receiver or cable.");
            MouseException best = null;
            foreach (var c in found)
            {
                try { return c.Open(); }
                catch (MouseException e) { if (best == null || Rank(e) > Rank(best)) best = e; }
                catch (System.ComponentModel.Win32Exception e) { if (best == null) best = new MouseException("Can't open the mouse: " + e.Message); }
            }
            throw best;
        }
        static int Rank(MouseException e) { return e is PickModelException ? 2 : e is MouseAsleepException ? 1 : 0; }

        public MouseState Read() { return _protocol.Read(); }

        /// <summary>Writes only what differs from the mouse's present state, then reads it back to confirm.</summary>
        public MouseState Write(MouseState want)
        {
            if (want.Caps.Key != Caps.Key) throw new MouseException("A different mouse is connected now. Press “Read from mouse again”.");
            var now = Read();
            if (now.Profile != want.Profile) throw new MouseException("The profile was changed on the mouse. Press “Read from mouse again”.");
            for (int attempt = 0; attempt < 3; attempt++)
            {
                _protocol.Push(now, want);
                now = Read();
                if (now.SameOptions(want) && now.SameDpi(want) && now.SameButtons(want)) return now;
            }
            throw new MouseException("The mouse didn't keep every setting. Press “Read from mouse again” and check the values.");
        }

        public void Dispose() { _port.Dispose(); }
    }

    /// <summary>A connected USB device that may be a mouse we know.</summary>
    public class Candidate { public bool Wireless; public Func<Mouse> Open; }
}
