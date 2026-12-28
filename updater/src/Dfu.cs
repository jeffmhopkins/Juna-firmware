// The STM32's built-in USB loader (ST AN3156, "DfuSe"). The order of requests follows dfu-util, which the maker recommends.
// Never sent: mass erase, read unprotect (it wipes the chip), option bytes.
using System;
using System.Threading;

namespace JunaUpdater
{
    public class UpdaterException : Exception { public UpdaterException(string m) : base(m) { } }
    public sealed class LostException : UpdaterException { public LostException(string m) : base(m) { } }
    public sealed class CancelledException : Exception { }

    public interface IControlPipe : IDisposable
    {
        // Both throw LostException when the device does not answer. In returns the number of bytes read.
        int In(byte request, ushort value, byte[] buffer, int length);
        void Out(byte request, ushort value, byte[] buffer, int length);
    }

    public sealed class Dfu : IDisposable
    {
        const byte DNLOAD = 1, UPLOAD = 2, GETSTATUS = 3, CLRSTATUS = 4, ABORT = 6;
        const int sIDLE = 2, sDNBUSY = 4, sDNLOAD_IDLE = 5, sMANIFEST = 7, sERROR = 10;
        readonly IControlPipe usb;
        readonly int xfer;
        public Action<int> Sleep = Thread.Sleep;

        public Dfu(IControlPipe pipe, int transferSize)
        {
            usb = pipe;
            // Block numbers count in the loader's own transfer size, so that exact size must be used.
            if (transferSize < 64 || transferSize > 4096 || transferSize % 32 != 0)
                throw new UpdaterException("The chip's USB loader reports an unexpected transfer size (" + transferSize + "). Nothing was changed.");
            xfer = transferSize;
        }
        public void Dispose() { usb.Dispose(); }

        struct Status { public int Code, State, Wait; }
        Status Get()
        {
            var b = new byte[6];
            if (usb.In(GETSTATUS, 0, b, 6) != 6) throw new LostException("Yuna gave an incomplete answer over USB.");
            return new Status { Code = b[0], Wait = b[1] | b[2] << 8 | b[3] << 16, State = b[4] };
        }
        static string Why(int code)
        {
            if (code == 0x0B) return "The chip is read-protected, so it cannot be backed up or updated this way.";
            return "The chip's USB loader reported error " + code + ".";
        }

        public void Idle()
        {
            for (int i = 0; i < 6; i++)
            {
                Status s = Get();
                if (s.State == sIDLE) return;
                if (s.State == sERROR) usb.Out(CLRSTATUS, 0, null, 0);
                else if (s.State == sDNBUSY) Sleep(Math.Min(s.Wait, 5000) + 1);
                else usb.Out(ABORT, 0, null, 0);
            }
            throw new LostException("The chip's USB loader does not become ready.");
        }

        void Finish()                                       // after a DNLOAD: run it and wait until it is done
        {
            int waited = 0;
            while (true)
            {
                Status s = Get();
                if (s.State == sERROR || s.Code != 0) { usb.Out(CLRSTATUS, 0, null, 0); throw new UpdaterException(Why(s.Code)); }
                if (s.State == sDNLOAD_IDLE) return;
                if (s.State != sDNBUSY) throw new UpdaterException("The chip's USB loader is in an unexpected state (" + s.State + ").");
                int ms = Math.Min(Math.Max(s.Wait, 1), 5000);
                Sleep(ms); waited += ms;
                if (waited > 40000) throw new LostException("Yuna stopped answering while writing.");
            }
        }
        void Command(byte op, uint address)
        {
            var b = new byte[5]; b[0] = op; Image.PutU32(b, 1, address);
            usb.Out(DNLOAD, 0, b, 5);
            Finish();
            Idle();
        }

        public byte[] Read(uint address, int length, Action<int> done)
        {
            Idle();
            Command(0x21, address);
            var r = new byte[length]; var b = new byte[xfer];
            int block = 2;
            for (int at = 0; at < length; )
            {
                int n = Math.Min(xfer, length - at);
                int got;
                try { got = usb.In(UPLOAD, (ushort)block++, b, n); }
                catch (LostException)
                {
                    // The loader refuses a read by stalling; its status then says why. Really gone: Get() throws as well.
                    Status s = Get();
                    if (s.Code != 0) { usb.Out(CLRSTATUS, 0, null, 0); throw new UpdaterException(Why(s.Code)); }
                    throw;
                }
                if (got != n) throw new LostException("Yuna sent less data than asked for.");
                Array.Copy(b, 0, r, at, n);
                at += n;
                if (done != null) done(at);
            }
            Idle();
            return r;
        }

        static void Guard(uint address, int length)         // bank 1 only, whatever a caller computes
        {
            if (address < Flash.Base || (ulong)address + (ulong)length > Flash.Base + 8 * (ulong)Flash.Sector || (address & 31) != 0)
                throw new InvalidOperationException("address outside Yuna's firmware and settings");
        }
        public void Erase(uint address)
        {
            Guard(address, Flash.Sector);
            if ((address & (Flash.Sector - 1)) != 0) throw new InvalidOperationException("not a sector");
            Idle();
            Command(0x41, address);
        }
        public void Write(uint address, byte[] data, int offset, int length)
        {
            Guard(address, length);
            if ((length & 31) != 0) throw new InvalidOperationException("not whole flash words");
            for (int at = 0; at < length; at += xfer)
            {
                int n = Math.Min(xfer, length - at);
                Command(0x21, address + (uint)at);
                var b = new byte[n]; Array.Copy(data, offset + at, b, 0, n);
                usb.Out(DNLOAD, 2, b, n);
                Finish();
            }
            Idle();
        }

        // Start the firmware. The chip leaves the bus while answering, so errors at the end are expected.
        public void Leave()
        {
            Idle();
            Command(0x21, Flash.Base);
            try { usb.Out(DNLOAD, 2, null, 0); Get(); }
            catch (LostException) { }
        }
    }
}
