
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace MacDesktop
{
public static class WgcCap
{
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint nlevels, uint sdk, out IntPtr device, out int level, out IntPtr ctx);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr graphicsDevice);

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDirect3DDxgiInterfaceAccess { [PreserveSig] int GetInterface([In] ref Guid iid, out IntPtr p);

    }

    [StructLayout(LayoutKind.Sequential)]
    struct D3D11_TEXTURE2D_DESC { public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CPUAccessFlags, MiscFlags; }
    [StructLayout(LayoutKind.Sequential)]
    struct D3D11_MAPPED_SUBRESOURCE { public IntPtr pData; public uint RowPitch, DepthPitch; }

    [ComImport, Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11Texture2D
    {
        void GetDevice(out IntPtr d); void GetPrivateData(); void SetPrivateData(); void SetPrivateDataInterface();
        void GetType(); void SetEvictionPriority(); void GetEvictionPriority();
        void GetDesc(out D3D11_TEXTURE2D_DESC d);
    }
    [ComImport, Guid("c0bfa96c-e089-44fb-8eaf-26f8796190da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11DeviceContext
    {
        void GetDevice(out IntPtr d); void GetPrivateData(); void SetPrivateData(); void SetPrivateDataInterface();
        void VSSetConstantBuffers(); void PSSetShaderResources(); void PSSetShader(); void PSSetSamplers(); void VSSetShader(); void DrawIndexed(); void Draw();
        [PreserveSig] int Map(IntPtr res, uint sub, uint type, uint flags, out D3D11_MAPPED_SUBRESOURCE m);
        void Unmap(IntPtr res, uint sub);
        void PSSetConstantBuffers(); void IASetInputLayout(); void IASetVertexBuffers(); void IASetIndexBuffer(); void DrawIndexedInstanced(); void DrawInstanced(); void GSSetConstantBuffers(); void GSSetShader(); void IASetPrimitiveTopology(); void VSSetShaderResources(); void VSSetSamplers(); void Begin(); void End(); void GetData(); void SetPredication(); void GSSetShaderResources(); void GSSetSamplers(); void OMSetRenderTargets(); void OMSetRenderTargetsAndUnorderedAccessViews(); void OMSetBlendState(); void OMSetDepthStencilState(); void SOSetTargets(); void DrawAuto(); void DrawIndexedInstancedIndirect(); void DrawInstancedIndirect(); void Dispatch(); void DispatchIndirect(); void RSSetState(); void RSSetViewports(); void RSSetScissorRects();
        void CopySubresourceRegion();
        void CopyResource(IntPtr dst, IntPtr src);
    }
    [ComImport, Guid("db6f6ddb-ac77-4e88-8253-819df9bbf140"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11Device
    {
        [PreserveSig] int CreateBuffer();
        [PreserveSig] int CreateTexture1D();
        [PreserveSig] int CreateTexture2D(ref D3D11_TEXTURE2D_DESC desc, IntPtr init, out IntPtr tex);
        void GetImmediateContext(out IntPtr ctx);
    }

    [DllImport("ole32.dll")] static extern int CoIncrementMTAUsage(out IntPtr cookie);
    static readonly object devGate = new object();
    static IntPtr mtaCookie;
    static IntPtr sharedDev, sharedCtx, sharedD3D;
    static IDirect3DDevice sharedDevice;

    // One D3D device for the whole process. Creating a new device (and capture session) on every capture
    // leaked threads and memory, which made the dock slower the longer it ran.
    static bool EnsureDevice()
    {
        lock (devGate)
        {
            if (sharedDevice != null) return true;
            try
            {
                if (mtaCookie == IntPtr.Zero) CoIncrementMTAUsage(out mtaCookie);
                IntPtr dev, ctx; int lvl;
                Marshal.ThrowExceptionForHR(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out dev, out lvl, out ctx));
                Guid dxgiIid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"); IntPtr dxgi;
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(dev, ref dxgiIid, out dxgi));
                IntPtr gd; int hr = CreateDirect3D11DeviceFromDXGIDevice(dxgi, out gd);
                Marshal.Release(dxgi);
                Marshal.ThrowExceptionForHR(hr);
                sharedDevice = (IDirect3DDevice)Marshal.GetObjectForIUnknown(gd);
                Marshal.Release(gd);
                sharedDev = dev; sharedCtx = ctx; sharedD3D = gd;
                return true;
            }
            catch { sharedDevice = null; return false; }
        }
    }

    static void DropDevice()
    {
        lock (devGate)
        {
            try { if (sharedDevice != null) { var d = sharedDevice as IDisposable; if (d != null) d.Dispose(); } } catch { }
            sharedDevice = null;
            if (sharedCtx != IntPtr.Zero) { Marshal.Release(sharedCtx); sharedCtx = IntPtr.Zero; }
            if (sharedDev != IntPtr.Zero) { Marshal.Release(sharedDev); sharedDev = IntPtr.Zero; }
        }
    }

    public static Bitmap Capture(long hwnd, int timeoutMs)
    {
        if (!EnsureDevice()) return null;
        Direct3D11CaptureFramePool pool = null;
        GraphicsCaptureSession session = null;
        Direct3D11CaptureFrame frame = null;
        IntPtr stg = IntPtr.Zero, tex = IntPtr.Zero;
        Bitmap result = null;
        try
        {
            var item = WgcItem.ForWindow(new IntPtr(hwnd));
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(sharedDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
            session = pool.CreateCaptureSession(item);
            try { session.IsCursorCaptureEnabled = false; } catch { }
            // Windows draws a coloured border around every window being captured; turn it off when allowed.
            try { session.IsBorderRequired = false; } catch { }
            session.StartCapture();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int got = 0;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                var fr = pool.TryGetNextFrame();
                if (fr != null) { if (frame != null) frame.Dispose(); frame = fr; got++; if (got >= 2) break; }
                Thread.Sleep(15);
            }
            if (frame != null)
            {
                var access = (IDirect3DDxgiInterfaceAccess)frame.Surface;
                Guid texIid = typeof(ID3D11Texture2D).GUID;
                Marshal.ThrowExceptionForHR(access.GetInterface(ref texIid, out tex));
                var t2d = (ID3D11Texture2D)Marshal.GetObjectForIUnknown(tex);
                D3D11_TEXTURE2D_DESC desc; t2d.GetDesc(out desc);
                var staging = desc; staging.Usage = 3; staging.BindFlags = 0; staging.CPUAccessFlags = 0x20000; staging.MiscFlags = 0; staging.MipLevels = 1;
                var device = (ID3D11Device)Marshal.GetObjectForIUnknown(sharedDev);
                Marshal.ThrowExceptionForHR(device.CreateTexture2D(ref staging, IntPtr.Zero, out stg));
                ID3D11DeviceContext dc;
                lock (devGate)
                {
                    dc = (ID3D11DeviceContext)Marshal.GetObjectForIUnknown(sharedCtx);
                    dc.CopyResource(stg, tex);
                    D3D11_MAPPED_SUBRESOURCE m;
                    Marshal.ThrowExceptionForHR(dc.Map(stg, 0, 1, 0, out m));
                    int w = (int)desc.Width, h = (int)desc.Height;
                    result = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                    var bd = result.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    for (int y = 0; y < h; y++)
                    {
                        var srcRow = new IntPtr(m.pData.ToInt64() + (long)y * m.RowPitch);
                        var dstRow = new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride);
                        byte[] row = new byte[w * 4];
                        Marshal.Copy(srcRow, row, 0, w * 4);
                        Marshal.Copy(row, 0, dstRow, w * 4);
                    }
                    result.UnlockBits(bd);
                    dc.Unmap(stg, 0);
                }
            }
        }
        catch { if (result != null) { result.Dispose(); result = null; } DropDevice(); }
        finally
        {
            if (stg != IntPtr.Zero) Marshal.Release(stg);
            if (tex != IntPtr.Zero) Marshal.Release(tex);
            try { if (frame != null) frame.Dispose(); } catch { }
            try { if (session != null) session.Dispose(); } catch { }
            try { if (pool != null) pool.Dispose(); } catch { }
        }
        return result;
    }

    // Fraction of sampled pixels that are (almost) fully transparent.
    public static double TransparentRatio(Bitmap b)
    {
        if (b == null) return 1;
        int tr = 0, n = 0;
        for (int y = 0; y < 24; y++)
            for (int x = 0; x < 24; x++)
            {
                var c = b.GetPixel(Math.Min(b.Width - 1, b.Width * x / 24 + b.Width / 48), Math.Min(b.Height - 1, b.Height * y / 24 + b.Height / 48));
                n++;
                if (c.A < 40) tr++;
            }
        return (double)tr / n;
    }
}
static class WgcItem
{
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop { IntPtr CreateForWindow(IntPtr window, ref Guid iid); }
    public static GraphicsCaptureItem ForWindow(IntPtr hwnd)
    {
        IntPtr hs; WindowsCreateString("Windows.Graphics.Capture.GraphicsCaptureItem", 44, out hs);
        Guid iid = typeof(IGraphicsCaptureItemInterop).GUID; IntPtr f;
        Marshal.ThrowExceptionForHR(RoGetActivationFactory(hs, ref iid, out f));
        var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(f);
        Guid itemIid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        return (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(interop.CreateForWindow(hwnd, ref itemIid));
    }
}
}
