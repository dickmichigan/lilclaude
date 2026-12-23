// The Windows share sheet, reached from a desktop window.
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;

namespace LilClaude
{
    public static class WinShare
    {
        [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDataTransferManagerInterop
        {
            IntPtr GetForWindow([In] IntPtr window, [In] ref Guid iid);
            void ShowShareUIForWindow(IntPtr window);
        }

        public static async Task File(IntPtr window, string path, bool show = true)
        {
            StorageFile file = await Wait(StorageFile.GetFileFromPathAsync(path));
            IDataTransferManagerInterop factory = (IDataTransferManagerInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(DataTransferManager));
            Guid iid = new Guid("a5caee9b-8708-49d1-8d36-67d25a8da00c");
            DataTransferManager manager = (DataTransferManager)Marshal.GetObjectForIUnknown(factory.GetForWindow(window, ref iid));
            TypedEventHandler<DataTransferManager, DataRequestedEventArgs> fill = null;
            fill = delegate(DataTransferManager s, DataRequestedEventArgs e)
            {
                manager.DataRequested -= fill;
                e.Request.Data.Properties.Title = file.Name;
                e.Request.Data.SetStorageItems(new IStorageItem[] { file });
            };
            manager.DataRequested += fill;
            if (!show) { manager.DataRequested -= fill; return; } // tests stop short of opening the sheet
            factory.ShowShareUIForWindow(window);
        }

        static Task<T> Wait<T>(IAsyncOperation<T> op)
        {
            TaskCompletionSource<T> done = new TaskCompletionSource<T>();
            op.Completed = delegate(IAsyncOperation<T> o, AsyncStatus s)
            {
                if (s == AsyncStatus.Completed) done.SetResult(o.GetResults());
                else done.SetException(o.ErrorCode ?? new OperationCanceledException());
            };
            return done.Task;
        }
    }
}
