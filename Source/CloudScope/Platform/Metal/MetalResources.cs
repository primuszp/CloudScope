using System;
using System.Runtime.Versioning;
using CloudScope.Loading;
using CloudScope.Platform.MacOS.ObjC;
using SharpMetal.Metal;

namespace CloudScope.Platform.Metal
{
    /// <summary>
    /// Lifetime helpers for the Metal objects the renderers create. SharpMetal hands out
    /// bare handles, so every renderer released them by hand; they all release them here now.
    /// </summary>
    [SupportedOSPlatform("macos")]
    internal static class MetalResources
    {
        /// <summary>All CPU-written buffers fail through the managed error channel instead of dereferencing a nil Metal allocation.</summary>
        public static MTLBuffer AllocateBuffer(MTLDevice device, ulong bytes, MTLResourceOptions storage)
        {
            if (bytes == 0) throw new ArgumentOutOfRangeException(nameof(bytes));
            var buffer = device.NewBuffer(bytes, storage);
            if (buffer.NativePtr == IntPtr.Zero) throw new OutOfMemoryException($"Metal could not allocate {bytes:N0} buffer bytes.");
            if (buffer.Contents == IntPtr.Zero) { Release(buffer.NativePtr); throw new InvalidOperationException("The Metal buffer is not CPU accessible."); }
            return buffer;
        }

        // On unified memory, a managed copy would duplicate the entire cloud on the GPU.
        public static MTLResourceOptions CloudStorageMode(MTLDevice device) =>
            device.HasUnifiedMemory
                ? MTLResourceOptions.ResourceStorageModeShared
                : MTLResourceOptions.ResourceStorageModeManaged;

        public static void MarkUploaded(MTLDevice device, MTLBuffer buffer, ulong offset, ulong length)
        {
            if (!device.HasUnifiedMemory)
                buffer.DidModifyRange(new SharpMetal.Foundation.NSRange { location = offset, length = length });
        }

        public static unsafe MTLBuffer CreateClassPalette(MTLDevice device)
        {
            const int PaletteSize = 256;
            ulong byteSize = (ulong)(PaletteSize * sizeof(MetalPaletteColor));
            var buffer = AllocateBuffer(device, byteSize, MTLResourceOptions.ResourceStorageModeManaged);
            var destination = (MetalPaletteColor*)buffer.Contents.ToPointer();
            for (int i = 0; i < PaletteSize; i++)
            {
                var color = ClassColorPalette.GetColor((byte)i);
                destination[i] = new MetalPaletteColor(color.X, color.Y, color.Z);
            }
            buffer.DidModifyRange(new SharpMetal.Foundation.NSRange { location = 0, length = byteSize });
            return buffer;
        }

        public static void Release(ref MTLBuffer[] buffers)
        {
            for (int i = 0; i < buffers.Length; i++)
                Release(ref buffers[i]);
            buffers = [];
        }

        /// <summary>Releases a Metal object handle, ignoring null.</summary>
        public static void Release(IntPtr nativePtr) => ObjectiveCRuntime.Release(nativePtr);

        /// <summary>Releases a buffer and resets the caller's field to the default handle.</summary>
        public static void Release(ref MTLBuffer buffer)
        {
            ObjectiveCRuntime.Release(buffer.NativePtr);
            buffer = default;
        }
    }
}
