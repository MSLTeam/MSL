using System;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace MSL.controls
{
    public class ImagePathConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => LoadImage(value as string);

        internal static BitmapImage LoadImage(string imagePath)
        {
            try
            {
                if (string.IsNullOrEmpty(imagePath))
                    return null;
                var uri = new Uri(imagePath, UriKind.RelativeOrAbsolute);
                if (!uri.IsAbsoluteUri && File.Exists(imagePath))
                    uri = new Uri(Path.GetFullPath(imagePath));
                BitmapImage bitmapImage = new BitmapImage();

                bitmapImage.BeginInit();
                bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                // server-icon.png 会在原路径被替换，OnLoad 释放文件但不会绕过 WPF 的 URI 缓存。
                if (uri.IsAbsoluteUri && uri.IsFile)
                    bitmapImage.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bitmapImage.UriSource = uri;
                bitmapImage.EndInit();

                return bitmapImage;
            }
            catch
            {
                return null;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

}
