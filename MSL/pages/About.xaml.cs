using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Net;
using System.Windows;
using Newtonsoft.Json.Linq;
using System.Windows.Controls;
using MSL.utils;
using MSL.langs;
using System.Diagnostics;

namespace MSL.pages
{
    public class SponsorItem
    {
        public string Name { get; set; }
        public string Avatar { get; set; }
        public decimal Amount { get; set; }
        public long Time { get; set; }
        public string Source { get; set; }
        public string Slogan { get; set; }
        public bool IsGold { get; set; }

        public string DisplayAmount => $"¥{Amount:0.##}";
        public bool HasSlogan => IsGold && !string.IsNullOrWhiteSpace(Slogan);
    }

    public class PackageNotice
    {
        public string Title { get; set; }
        public string License { get; set; }
        public string Url { get; set; }
    }

    public partial class About : Page
    {
        private bool _loadingSponsors;

        public class Stargazer
        {
            public string User { get; set; }
            public string AvatarUrl { get; set; }
        }

        public class Contributor
        {
            public string User { get; set; }
            public string AvatarUrl { get; set; }
            public string Description { get; set; }
        }

        private List<Stargazer> _allStars = new List<Stargazer>();
        private ObservableCollection<Stargazer> _displayStars = new ObservableCollection<Stargazer>();
        private ObservableCollection<Contributor> _contributors = new ObservableCollection<Contributor>();
        private ObservableCollection<SponsorItem> _sponsors = new ObservableCollection<SponsorItem>();

        public About()
        {
            InitializeComponent();
            StarsItemsControl.ItemsSource = _displayStars;
            ContributorsItemsControl.ItemsSource = _contributors;
            SponsorsItemsControl.ItemsSource = _sponsors;
            VersionText.Text = "v" + typeof(About).Assembly.GetName().Version;
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            // 页面会被主窗口复用，切换语言后重新生成贡献者说明。
            LoadContributorsData();
            LoadSponsorsDataAsync();
        }

        private void LoadContributorsData()
        {
            _contributors.Clear();
            _contributors.Add(new Contributor
            {
                User = "Weheal",
                AvatarUrl = "https://avatars.githubusercontent.com/u/77955152?v=4",
                Description = LanguageManager.Instance["Page_About_Founder"]
            });
            _contributors.Add(new Contributor
            {
                User = "xiaoyu",
                AvatarUrl = "https://avatars.githubusercontent.com/u/58876608?v=4",
                Description = LanguageManager.Instance["Page_About_Developer"]
            });
            _contributors.Add(new Contributor
            {
                User = "LxHTT",
                AvatarUrl = "https://avatars.githubusercontent.com/u/98154001?v=4",
                Description = LanguageManager.Instance["Page_About_ContributorFrp"]
            });
        }

        private JArray StarUserInfo;

        private async void LoadStarsDataAsync(bool isIniting=false)
        {
            try
            {
                if (isIniting)
                {
                    HttpResponse response = await HttpService.GetApiAsync("/stat/stars?project=MSL&count=100");
                    if (response.HttpResponseCode == HttpStatusCode.OK)
                    {
                        JObject json = JObject.Parse(response.HttpResponseContent.ToString());
                        if ((int)json["code"] == 200)
                        {
                            StarUserInfo = json["data"]["data"] as JArray;

                        }
                    }
                    else
                    {
                        return;
                    }
                }
                if (StarUserInfo != null)
                {
                    foreach (var item in StarUserInfo)
                    {
                        _allStars.Add(new Stargazer
                        {
                            User = item["user"].ToString(),
                            AvatarUrl = item["avatar"].ToString()
                        });
                    }
                }

                int loadCount = Math.Min(50, _allStars.Count);
                for (int i = 0; i < loadCount; i++)
                    _displayStars.Add(_allStars[i]);

                if (_allStars.Count > 50)
                    BtnLoadMoreStars.Visibility = Visibility.Visible;
            }
            catch (Exception) { }
        }

        private async void BtnLoadMoreStars_Click(object sender, RoutedEventArgs e)
        {
            /*
            BtnLoadMoreStars.Visibility = Visibility.Collapsed;
            int currentCount = _displayStars.Count;
            int totalCount = _allStars.Count;

            for (int i = currentCount; i < totalCount; i++)
            {
                _displayStars.Add(_allStars[i]);
                if (i % 20 == 0)
                    await System.Threading.Tasks.Task.Delay(1);
            }
            */
            Process.Start("https://github.com/MSLTeam/MSL/");
        }

        private async void LoadSponsorsDataAsync()
        {
            if (_loadingSponsors) return;
            _loadingSponsors = true;
            try
            {
                HttpResponse response = await HttpService.GetAsync("https://user.mslmc.net/api/sponsor/public", headerUAMode: 2);
                if (response.HttpResponseCode == HttpStatusCode.OK && response.HttpResponseContent != null)
                {
                    JObject json = JObject.Parse(response.HttpResponseContent.ToString());
                    if ((int)json["code"] == 200 && json["data"] != null)
                    {
                        _sponsors.Clear();
                        var data = json["data"];
                        var goldList = data["goldSponsors"] as JArray;
                        if (goldList != null)
                        {
                            foreach (var item in goldList)
                            {
                                _sponsors.Add(new SponsorItem
                                {
                                    Name = item["name"]?.ToString().Trim() ?? "",
                                    Avatar = item["avatar"]?.ToString() ?? "",
                                    Amount = item["amount"] != null ? (decimal)item["amount"] : 0m,
                                    Time = item["time"] != null ? (long)item["time"] : 0L,
                                    Source = item["source"]?.ToString() ?? "",
                                    Slogan = item["slogan"]?.ToString() ?? "",
                                    IsGold = true
                                });
                            }
                        }
                        var normalList = data["normalSponsors"] as JArray;
                        if (normalList != null)
                        {
                            foreach (var item in normalList)
                            {
                                _sponsors.Add(new SponsorItem
                                {
                                    Name = item["name"]?.ToString().Trim() ?? "",
                                    Avatar = item["avatar"]?.ToString() ?? "",
                                    Amount = item["amount"] != null ? (decimal)item["amount"] : 0m,
                                    Time = item["time"] != null ? (long)item["time"] : 0L,
                                    Source = item["source"]?.ToString() ?? "",
                                    Slogan = "",
                                    IsGold = false
                                });
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogHelper.Write.Error($"获取赞助者列表异常: {ex.Message}");
            }
            finally
            {
                _loadingSponsors = false;
            }
        }

        private void BtnAfdian_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://afdian.com/a/mslteam") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                LogHelper.Write.Error($"打开爱发电链接失败: {ex.Message}");
            }
        }
    }
}
