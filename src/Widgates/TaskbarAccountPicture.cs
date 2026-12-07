using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.System;

namespace Widgates
{
    internal static class TaskbarAccountPicture
    {
        internal static async Task<BitmapSource> ReadAsync()
        {
            try
            {
                var discovered = await Complete(User.FindAllAsync());
                if (discovered == null) return null;
                var users = discovered.Where(user => user.Type == UserType.LocalUser
                    && user.AuthenticationStatus == UserAuthenticationStatus.LocallyAuthenticated).ToArray();
                if (users.Length != 1) return null;
                var picture = await Complete(users[0].GetPictureAsync(UserPictureSize.Size64x64));
                if (picture == null) return null;
                using (var stream = await Complete(picture.OpenReadAsync()))
                {
                    if (stream == null || stream.Size == 0 || stream.Size > PreviewImage.MaximumBytes) return null;
                    using (var reader = new DataReader(stream))
                    {
                        var bytes = new byte[await Complete(reader.LoadAsync((uint)stream.Size))];
                        reader.ReadBytes(bytes);
                        return await Task.Run(() =>
                        {
                            using (var buffer = new MemoryStream(bytes, false)) return PreviewImage.Decode(buffer, 96);
                        });
                    }
                }
            }
            catch (Exception) { return null; }
        }

        private static Task<T> Complete<T>(IAsyncOperation<T> operation)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (current, state) =>
            {
                try { completion.TrySetResult(current.GetResults()); }
                catch (Exception error) { completion.TrySetException(error); }
            };
            return OperationDeadline.Run(completion.Task, operation.Cancel, 5000);
        }
    }
}
