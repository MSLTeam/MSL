using HandyControl.Data;
using HandyControl.Themes;
using HandyControl.Tools;
using MSL.utils.Config;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MSL.utils
{
    /// <summary>
    /// 共享皮肤管理 — MainWindow 和 ServerRunner 共用
    /// </summary>
    public static class SkinHelper
    {
        public static ImageBrush BackImageBrush;

        /// <summary>
        /// 应用皮肤样式到指定窗口
        /// </summary>
        /// <param name="window">目标窗口</param>
        /// <param name="sideMenuPanel">侧边栏面板（可为 null）</param>
        /// <param name="contentBorder">内容区域容器（可为 null）</param>
        /// <param name="shellBodyGrid">外壳主体容器（用于无背景图时托出内容区四角圆角，可为 null）</param>
        public static void ApplySkin(Window window, Panel sideMenuPanel = null, FrameworkElement contentBorder = null, Panel shellBodyGrid = null)
        {
            try
            {
                var cfg = AppConfig.Current;
                if (cfg.MicaEffect)
                {
                    if (File.Exists("MSL\\Background.png")) DisposeBackImage(window, contentBorder);
                    ChangeTitleStyle(window, true, isMica: true);
                    ThemeManager.Current.UsingSystemTheme = true;
                    window.SetValue(HandyControl.Controls.Window.SystemBackdropTypeProperty, BackdropType.Auto);
                    window.SetValue(HandyControl.Controls.Window.SystemBackdropTypeProperty, BackdropType.Mica);
                    if (shellBodyGrid != null)
                        shellBodyGrid.Background = Brushes.Transparent;
                    if (sideMenuPanel != null)
                        sideMenuPanel.Background = Brushes.Transparent;
                    if (contentBorder is Border micaContentBorder)
                    {
                        micaContentBorder.SetResourceReference(Border.BackgroundProperty, "ContentRegionBrush");
                        micaContentBorder.BorderThickness = new Thickness(1);
                        micaContentBorder.Margin = new Thickness(0, 0, 8, 8);
                    }
                }
                else
                {
                    window.SetValue(HandyControl.Controls.Window.SystemBackdropTypeProperty, BackdropType.Auto);
                    window.SetResourceReference(Control.BackgroundProperty, "BackgroundBrush");
                    bool hasBackImage = File.Exists("MSL\\Background.png");
                    bool useTranslucentShell = hasBackImage || cfg.SemitransparentTitle;

                    if (hasBackImage)
                    {
                        // 有自定义背景图时：外层容器完全透明不叠白纱，只保留左侧栏自身 0.7 半透明，让壁纸完整透出内容区
                        if (shellBodyGrid != null)
                            shellBodyGrid.Background = Brushes.Transparent;
                        if (sideMenuPanel != null)
                            sideMenuPanel.SetResourceReference(Panel.BackgroundProperty, "SideMenuBrush");
                    }
                    else
                    {
                        if (shellBodyGrid != null)
                            shellBodyGrid.SetResourceReference(Panel.BackgroundProperty, useTranslucentShell ? "SideMenuBrush" : "ShellSideMenuBrush");
                        if (sideMenuPanel != null)
                        {
                            if (shellBodyGrid != null)
                                sideMenuPanel.Background = Brushes.Transparent;
                            else
                                sideMenuPanel.SetResourceReference(Panel.BackgroundProperty, useTranslucentShell ? "SideMenuBrush" : "ShellSideMenuBrush");
                        }
                    }

                    if (cfg.DarkTheme == "Auto")
                    {
                        ThemeManager.Current.UsingSystemTheme = true;
                    }
                    else
                    {
                        ThemeManager.Current.UsingSystemTheme = false;
                        if (!string.IsNullOrEmpty(cfg.SkinColor))
                        {
                            try
                            {
                                ThemeManager.Current.AccentColor = (Brush)new BrushConverter().ConvertFromString(cfg.SkinColor);
                            }
                            catch { }
                        }
                    }

                    ChangeTitleStyle(window, useTranslucentShell);

                    if (hasBackImage)
                    {
                        if (BackImageBrush != null)
                        {
                            BackImageBrush = null;
                            GC.Collect();
                        }
                        BackImageBrush = new ImageBrush(GetImage("MSL\\Background.png"))
                        {
                            Stretch = Stretch.UniformToFill
                        };
                        window.Background = BackImageBrush;
                        if (contentBorder is Border bgContentBorder)
                        {
                            bgContentBorder.Background = Brushes.Transparent;
                            bgContentBorder.BorderThickness = new Thickness(0);
                            bgContentBorder.Margin = new Thickness(0);
                        }
                        else if (contentBorder is Control ctrl)
                        {
                            ctrl.BorderThickness = new Thickness(0);
                        }
                    }
                    else
                    {
                        DisposeBackImage(window, contentBorder);
                        if (contentBorder is Border normalContentBorder)
                        {
                            normalContentBorder.SetResourceReference(Border.BackgroundProperty, "BackgroundBrush");
                            normalContentBorder.BorderThickness = new Thickness(1);
                            normalContentBorder.Margin = new Thickness(0, 0, 8, 8);
                        }
                    }
                }
            }
            catch { }
        }

        public static void ChangeTitleStyle(Window window, bool isSemitransparent, bool isMica = false)
        {
            if (isMica)
            {
                window.SetValue(HandyControl.Controls.Window.NonClientAreaBackgroundProperty, Brushes.Transparent);
            }
            else if (isSemitransparent)
            {
                window.SetResourceReference(HandyControl.Controls.Window.NonClientAreaBackgroundProperty, "SideMenuBrush");
            }
            else
            {
                window.SetResourceReference(HandyControl.Controls.Window.NonClientAreaBackgroundProperty, "ShellTitleBarBrush");
            }

            window.SetResourceReference(HandyControl.Controls.Window.NonClientAreaForegroundProperty, "PrimaryTextBrush");
            window.SetResourceReference(HandyControl.Controls.Window.CloseButtonForegroundProperty, "PrimaryTextBrush");
            window.SetResourceReference(HandyControl.Controls.Window.OtherButtonForegroundProperty, "PrimaryTextBrush");
            window.SetResourceReference(HandyControl.Controls.Window.OtherButtonHoverForegroundProperty, "PrimaryTextBrush");
            window.SetResourceReference(HandyControl.Controls.Window.OtherButtonHoverBackgroundProperty, "SideMenuHoverBrush");
        }

        private static void DisposeBackImage(Window window, FrameworkElement contentBorder)
        {
            if (BackImageBrush == null) return;
            window.SetResourceReference(Control.BackgroundProperty, "BackgroundBrush");
            if (contentBorder is Border border)
                border.SetResourceReference(Border.BackgroundProperty, "BackgroundBrush");
            else if (contentBorder is Control ctrl)
                ctrl.BorderThickness = new Thickness(0);
            _ = Task.Run(async () =>
            {
                await Task.Delay(400);
                BackImageBrush = null;
                await Task.Delay(100);
                GC.Collect();
            });
        }

        private static BitmapImage GetImage(string imagePath)
        {
            var bitmap = new BitmapImage();
            if (!File.Exists(imagePath)) return bitmap;
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            using (var ms = new MemoryStream(File.ReadAllBytes(imagePath)))
            {
                bitmap.StreamSource = ms;
                bitmap.EndInit();
                bitmap.Freeze();
            }
            return bitmap;
        }
    }
}
