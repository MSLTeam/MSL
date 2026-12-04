using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MSL.pages.frpProviders.MSLFrp
{
    internal static class MSLFrpTunnelHelper
    {
        public const int MaxBindDomains = 32;

        private static readonly Regex DnsLabelRegex = new(@"^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$", RegexOptions.Compiled);
        private static readonly Regex IPv4Regex = new(@"^\d+(\.\d+){3}$", RegexOptions.Compiled);

        internal sealed class ProhibitedServiceItem
        {
            public string Title { get; set; }
            public string Detail { get; set; }
        }

        public static readonly IReadOnlyList<ProhibitedServiceItem> ProhibitedItems =
        [
            new ProhibitedServiceItem
            {
                Title = "代理转发与虚拟组网服务",
                Detail = "严禁搭建 VPN 中转、代理转发（如 Clash、V2Ray、SS/SSR 等），以及 EasyTier、ZeroTier、Tailscale 等虚拟组网与流量中继节点，禁止将共享隧道用作代理跳板。"
            },
            new ProhibitedServiceItem
            {
                Title = "直播与远程控制串流服务",
                Detail = "严禁搭建直播推流、音视频流媒体分发，以及远程桌面 / 云游戏串流（如 Sunshine、Moonlight、Parsec 等持续高码率传输）；日常低频 SSH 等轻量管理不受影响。"
            },
            new ProhibitedServiceItem
            {
                Title = "大流量下载与 P2P 分发",
                Detail = "严禁搭建 BT / PT 挂机下载、网盘直链加速、公共图床、静态资源分发或大文件下载站等长期占用共享节点高带宽的服务。"
            },
            new ProhibitedServiceItem
            {
                Title = "违法违规及网络攻击业务",
                Detail = "严禁映射未备案或涉黄赌毒、诈骗、木马、侵权内容站点，严禁用于端口扫描、DDoS / CC 发包、爬虫代理池、自动化刷单及加密货币挖矿等高风险违规业务。"
            }
        ];

        public static string NormalizeDomain(string raw)
        {
            return raw?.Trim().ToLowerInvariant().TrimEnd('.') ?? string.Empty;
        }

        public static bool IsValidDomain(string domain)
        {
            if (string.IsNullOrEmpty(domain) || domain.Length > 253)
            {
                return false;
            }

            string host = domain.StartsWith("*.", StringComparison.Ordinal) ? domain.Substring(2) : domain;
            string[] labels = host.Split('.');
            if (labels.Length <= 1 || IPv4Regex.IsMatch(host))
            {
                return false;
            }

            return labels.All(label => DnsLabelRegex.IsMatch(label));
        }

        public static (string RecordType, string Target) ResolveDnsRecord(string nodeDomain, string nodeIp)
        {
            string target = !string.IsNullOrWhiteSpace(nodeDomain) ? nodeDomain.Trim() : nodeIp?.Trim();
            if (string.IsNullOrEmpty(target))
            {
                return (null, null);
            }
            if (target.Contains(":"))
            {
                return ("AAAA", target);
            }
            if (IPv4Regex.IsMatch(target))
            {
                return ("A", target);
            }
            return ("CNAME", target);
        }
    }
}
