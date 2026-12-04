using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Threading.Tasks;

namespace MSL.utils
{
    #region MSLFRP Api
    internal class MSLFrpApi
    {
        private static string ApiUrl { get; } = "https://user.mslmc.net/api";
        private static string _userToken;
        public static string UserToken
        {
            get => _userToken;
            set
            {
                if (_userToken == value) return;
                _userToken = value;
                if (string.IsNullOrEmpty(value))
                {
                    ClearCachedUserInfo();
                }
                else
                {
                    UserStateChanged?.Invoke();
                }
            }
        }

        public static event Action UserStateChanged;
        public static long? CurrentUid { get; private set; }
        public static string CurrentEmail { get; private set; }
        public static string CurrentAvatar { get; private set; }
        public static string CurrentUsername { get; private set; }
        public static bool IsUserLoggedIn => !string.IsNullOrEmpty(UserToken);

        public static void UpdateCachedUserInfo(JToken userData)
        {
            if (userData == null) return;
            CurrentUid = userData["uid"]?.Value<long>();
            CurrentEmail = userData["email"]?.ToString();
            CurrentAvatar = userData["avatar"]?.ToString();
            CurrentUsername = userData["username"]?.ToString();
            UserStateChanged?.Invoke();
        }

        public static void ClearCachedUserInfo()
        {
            CurrentUid = null;
            CurrentEmail = null;
            CurrentAvatar = null;
            CurrentUsername = null;
            UserStateChanged?.Invoke();
        }

        public static void Logout()
        {
            _userToken = string.Empty;
            if (Config.Config.Read("MSLUserAccessToken") != null)
                Config.Config.Remove("MSLUserAccessToken");
            ClearCachedUserInfo();
        }

        public static async Task<bool> RestoreAndFetchUserInfoAsync()
        {
            try
            {
                string token = !string.IsNullOrEmpty(_userToken)
                    ? _userToken
                    : Config.Config.Read("MSLUserAccessToken")?.ToString();
                if (string.IsNullOrEmpty(token))
                {
                    ClearCachedUserInfo();
                    return false;
                }

                HttpResponse res = await HttpService.GetAsync(ApiUrl + "/user/info", headers =>
                {
                    headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }, 1);

                if (res.HttpResponseCode == HttpStatusCode.OK && res.HttpResponseContent != null)
                {
                    JObject jobj = JObject.Parse(res.HttpResponseContent.ToString());
                    int? code = jobj["code"]?.Value<int>();
                    if (code == 200 && jobj["data"] != null && jobj["data"].Type != JTokenType.Null)
                    {
                        _userToken = token;
                        UpdateCachedUserInfo(jobj["data"]);
                        _ = HttpService.PostAsync(ApiUrl + "/user/renewToken", HttpService.PostContentType.None, configureHeaders: headers =>
                        {
                            headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        }, headerUAMode: 1);
                        return true;
                    }

                    if (code == 401)
                    {
                        Logout();
                    }
                }
                else if (res.HttpResponseCode == HttpStatusCode.Unauthorized)
                {
                    Logout();
                }
            }
            catch (Exception ex)
            {
                LogHelper.Write.Warn($"获取 MSL 用户信息失败: {ex.Message}");
            }
            return false;
        }

        public static async Task<(int Code, JToken Data, string Msg)> ApiGet(string route, bool noAuth = false)
        {
            HttpResponse res;
            if (noAuth)
            {
                res = await HttpService.GetAsync(ApiUrl + route, headerUAMode: 1);
            }
            else
            {
                res = await HttpService.GetAsync(ApiUrl + route, headers =>
                {
                    headers.Authorization = new AuthenticationHeaderValue("Bearer", UserToken);
                }, 1);
            }

            if (res.HttpResponseCode == HttpStatusCode.OK)
            {
                JObject jobj = JObject.Parse((string)res.HttpResponseContent);
                if (jobj["code"].Value<int>() != 200)
                {
                    return ((int)jobj["code"], null, jobj["msg"].ToString());
                }
                return ((int)jobj["code"], jobj["data"]?.Type == JTokenType.Null ? null : jobj["data"], jobj["msg"]?.ToString());
            }
            else
            {
                return ((int)res.HttpResponseCode, null, $"({(int)res.HttpResponseCode}){res.HttpResponseContent}");
            }
        }

        public static async Task<(int Code, JToken Data, string Msg)> ApiPost(string route, HttpService.PostContentType contentType, object parameterData,bool noAuth=false)
        {
            HttpResponse res;
            if (noAuth)
            {
                res = await HttpService.PostAsync(ApiUrl + route, contentType, parameterData);
            }
            else
            {
                var headersAction = new Action<HttpRequestHeaders>(headers =>
                {
                    headers.Add("Authorization", $"Bearer {UserToken}");
                });

                res = await HttpService.PostAsync(ApiUrl + route, contentType, parameterData, headersAction);
            }
            if (res.HttpResponseCode == HttpStatusCode.OK)
            {
                var json = JObject.Parse((string)res.HttpResponseContent);
                return ((int)json["code"], json["data"]?.Type == JTokenType.Null ? null : json["data"], json["msg"]?.ToString());
            }
            return ((int)res.HttpResponseCode, null, $"({(int)res.HttpResponseCode}){res.HttpResponseContent}");
        }

        public static async Task<(int Code, string Msg, JObject ContentInfo)> UserLogin(string token, string email = "", string password = "", string auth2fa = "", bool saveToken = false)
        {
            if (string.IsNullOrEmpty(token))
            {
                // 发送邮箱和密码，请求登录，获取MSL-User-Token
                try
                {
                    JObject body;
                    if (string.IsNullOrEmpty(auth2fa))
                    {
                        body = new JObject
                        {
                            ["email"] = email,
                            ["password"] = password
                        };
                    }
                    else
                    {
                        body = new JObject
                        {
                            ["email"] = email,
                            ["password"] = password,
                            ["twoFactorAuthKey"] = auth2fa
                        };
                    }
                    HttpResponse res = await HttpService.PostAsync(ApiUrl + "/user/login", 0, body);
                    if (res.HttpResponseCode == HttpStatusCode.OK)
                    {
                        JObject LoginResponse = JObject.Parse((string)res.HttpResponseContent);
                        if (LoginResponse["code"].Value<int>() != 200)
                        {
                            return ((int)LoginResponse["code"], LoginResponse["msg"].ToString(), LoginResponse);
                        }
                        token = LoginResponse["data"]["token"].ToString();
                    }
                    else
                    {
                        return ((int)res.HttpResponseCode, res.HttpResponseContent.ToString(), null);
                    }
                }
                catch (Exception ex)
                {
                    return (0, ex.Message, null);
                }
            }

            try
            {
                var headersAction = new Action<HttpRequestHeaders>(headers =>
                {
                    headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                });
                HttpResponse res = await HttpService.GetAsync(ApiUrl + "/frp/userInfo", headersAction, 1);
                if (res.HttpResponseCode == HttpStatusCode.OK)
                {
                    var loginRes = JObject.Parse(res.HttpResponseContent.ToString());
                    if ((int)loginRes["code"] != 200)
                    {
                        if (Config.Config.Read("MSLUserAccessToken") != null)
                            Config.Config.Remove("MSLUserAccessToken");
                        return ((int)loginRes["code"], loginRes["msg"].ToString(), null);
                    }
                    UserToken = token;
                    if (saveToken)
                    {
                        Config.Config.Write("MSLUserAccessToken", token);
                    }

                    // 用户登陆成功后，发送POST请求续期Token，并后台同步用户基础资料
                    _ = await HttpService.PostAsync(ApiUrl + "/user/renewToken", HttpService.PostContentType.None, configureHeaders: headersAction, headerUAMode: 1);
                    _ = RestoreAndFetchUserInfoAsync();
                    return (200, string.Empty, JObject.Parse(res.HttpResponseContent.ToString()));
                }
                else
                {
                    if (Config.Config.Read("MSLUserAccessToken") != null)
                        Config.Config.Remove("MSLUserAccessToken");
                    return ((int)res.HttpResponseCode, res.HttpResponseContent.ToString(), null);
                }
            }
            catch (Exception ex)
            {
                return (0, ex.Message, null);
            }
        }

        // 隧道相关
        internal class TunnelInfo
        {
            // Tunnel ID
            public int ID { get; set; }
            // Tunnel Name
            public string Name { get; set; }
            // Tunnel Node(隧道节点)
            public string Node { get; set; }
            public int NodeID { get; set; }
            public string NodeDomain { get; set; }
            public string NodeIP { get; set; }
            // Local IP
            public string LIP { get; set; }
            // Local Port
            public string LPort { get; set; }
            // Remote Port
            public string RPort { get; set; }
            // Tunnel Type (tcp / udp / http / https)
            public string Type { get; set; }
            // Bound Domains for HTTP/HTTPS
            public List<string> BindDomains { get; set; } = [];
            public bool AutoTls { get; set; }
            // Tunnel Status
            public bool Online { get; set; }
            public string Remarks { get; set; }
            // Transport Acceleration Protocol (tcp / kcp / wss)
            public string Protocol { get; set; }
            public string Ban { get; set; }

            public bool IsWebTunnel => string.Equals(Type, "HTTP", StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(Type, "HTTPS", StringComparison.OrdinalIgnoreCase);
            public string TypeUpper => string.IsNullOrWhiteSpace(Type) ? "TCP" : Type.ToUpperInvariant();
            public string AccelUpper => string.IsNullOrWhiteSpace(Protocol) ? "TCP" : Protocol.ToUpperInvariant();
            public bool HasAccelProtocol => !string.IsNullOrWhiteSpace(Protocol)
                                         && !Protocol.Equals("tcp", StringComparison.OrdinalIgnoreCase);
            public bool IsBanned => !string.IsNullOrWhiteSpace(Ban);
            public string DisplayTarget
            {
                get
                {
                    if (!IsWebTunnel)
                    {
                        return $":{RPort}";
                    }
                    if (BindDomains == null || BindDomains.Count == 0)
                    {
                        return "—";
                    }
                    return BindDomains.Count == 1
                        ? BindDomains[0]
                        : $"{BindDomains[0]} (+{BindDomains.Count - 1})";
                }
            }
        }

        public static async Task<(int Code, List<TunnelInfo> Tunnels, string Msg)> GetTunnelList()
        {
            try
            {
                // 先获取节点列表以建立ID与节点信息的映射
                Dictionary<int, (string Name, string Domain, string IP)> nodeDictionary = new Dictionary<int, (string, string, string)>();

                // 获取节点列表
                HttpResponse nodeRes = await HttpService.GetAsync(ApiUrl + "/frp/nodeList", headers =>
                {
                    headers.Authorization = new AuthenticationHeaderValue("Bearer", UserToken);
                }, 1);

                if (nodeRes.HttpResponseCode == HttpStatusCode.OK)
                {
                    JObject nodeJobj = JObject.Parse((string)nodeRes.HttpResponseContent);
                    if (nodeJobj["code"].Value<int>() != 200)
                    {
                        return ((int)nodeJobj["code"], null, "获取节点列表失败！" + nodeJobj["msg"].ToString());
                    }

                    JArray jsonNodes = (JArray)nodeJobj["data"];
                    foreach (var node in jsonNodes)
                    {
                        int nodeId = node["id"].Value<int>();
                        string nodeName = node["node"]?.ToString();
                        string nodeDomain = node["domain"]?.Type == JTokenType.Null ? null : node["domain"]?.ToString();
                        string nodeIp = node["ip"]?.Type == JTokenType.Null ? null : node["ip"]?.ToString();
                        nodeDictionary[nodeId] = (nodeName, nodeDomain, nodeIp);
                    }
                }
                else
                {
                    return ((int)nodeRes.HttpResponseCode, null, $"获取节点列表失败！({(int)nodeRes.HttpResponseCode}){nodeRes.HttpResponseContent}");
                }

                // 绑定对象
                List<TunnelInfo> tunnels = [];

                // 获取隧道列表
                HttpResponse res = await HttpService.GetAsync(ApiUrl + "/frp/getTunnelList", headers =>
                {
                    headers.Authorization = new AuthenticationHeaderValue("Bearer", UserToken);
                }, 1);
                if (res.HttpResponseCode == HttpStatusCode.OK)
                {
                    JObject jobj_tunn = JObject.Parse((string)res.HttpResponseContent);
                    if (jobj_tunn["code"].Value<int>() != 200)
                    {
                        return ((int)jobj_tunn["code"], null, "获取隧道列表失败！" + jobj_tunn["msg"].ToString());
                    }

                    JArray JsonTunnels = (JArray)jobj_tunn["data"];
                    foreach (var item in JsonTunnels)
                    {
                        int nodeId = item["node_id"].Value<int>();
                        bool hasNode = nodeDictionary.TryGetValue(nodeId, out var nodeMeta);
                        string tunnelType = item["type"]?.ToString() ?? "tcp";

                        List<string> bindDomains = [];
                        if (item["bind_domains"] is JArray bdArray)
                        {
                            foreach (var d in bdArray)
                            {
                                string val = d?.ToString()?.Trim();
                                if (!string.IsNullOrEmpty(val))
                                {
                                    bindDomains.Add(val);
                                }
                            }
                        }
                        else
                        {
                            string rawDomain = item["bind_domain"]?.Type == JTokenType.Null ? null : item["bind_domain"]?.ToString();
                            if (!string.IsNullOrWhiteSpace(rawDomain))
                            {
                                foreach (var d in rawDomain.Split('|'))
                                {
                                    string val = d?.Trim();
                                    if (!string.IsNullOrEmpty(val))
                                    {
                                        bindDomains.Add(val);
                                    }
                                }
                            }
                        }

                        bool autoTls = tunnelType.Equals("https", StringComparison.OrdinalIgnoreCase)
                                    && ((item["auto_tls"]?.Type == JTokenType.Boolean && item["auto_tls"].Value<bool>())
                                        || ((int?)item["auto_tls"] ?? 0) == 1);
                        bool online = item["status"]?.Type == JTokenType.Boolean
                                    ? item["status"].Value<bool>()
                                    : ((int?)item["status"] ?? 0) == 1;
                        string ban = item["ban"]?.Type == JTokenType.Null ? null : item["ban"]?.ToString();

                        tunnels.Add(new TunnelInfo
                        {
                            ID = item["id"].Value<int>(),
                            Name = $"{item["name"]}",
                            Node = hasNode ? nodeMeta.Name : "未知节点",
                            NodeID = nodeId,
                            NodeDomain = hasNode ? nodeMeta.Domain : null,
                            NodeIP = hasNode ? nodeMeta.IP : null,
                            LIP = $"{item["local_ip"]}",
                            LPort = $"{item["local_port"]}",
                            RPort = $"{item["remote_port"]}",
                            Type = tunnelType.ToUpperInvariant(),
                            BindDomains = bindDomains,
                            AutoTls = autoTls,
                            Online = online,
                            Remarks = $"{item["remarks"]}",
                            Protocol = item["protocol"] != null && item["protocol"].Type != JTokenType.Null
                                ? (string)item["protocol"]
                                : (item["use_kcp"] != null && item["use_kcp"].Type != JTokenType.Null && item["use_kcp"].Value<int>() == 1 ? "kcp" : "tcp"),
                            Ban = string.IsNullOrWhiteSpace(ban) ? null : ban
                        });
                    }
                    return (200, tunnels, string.Empty);
                }
                return ((int)res.HttpResponseCode, null, $"获取隧道列表失败！({(int)res.HttpResponseCode}){res.HttpResponseContent}");
            }
            catch (Exception ex)
            {
                return (200, null, ex.Message);
            }
        }

        // 获取某个隧道的配置文件
        public static async Task<(int Code, string Msg)> GetTunnelConfig(int tunnelID,string configType = "toml")
        {
            try
            {
                //请求头 token
                var headersAction = new Action<HttpRequestHeaders>(headers =>
                {
                    headers.Add("Authorization", $"Bearer {UserToken}");
                });

                HttpResponse res = await HttpService.GetAsync($"{ApiUrl}/frp/getTunnelConfig?id={tunnelID}&format={configType}", headersAction, 1);
                JObject json = JObject.Parse((string)res.HttpResponseContent);
                if (json["code"].Value<int>() != 200)
                {
                    return ((int)json["code"], json["msg"].ToString());
                }
                return (200, (string)json["data"]);

            }
            catch (Exception ex)
            {
                return (0, ex.Message);
            }
        }

        // 删除隧道
        public static async Task<(int Code, string Msg)> DelTunnel(int id)
        {
            try
            {
                //请求头 token
                var headersAction = new Action<HttpRequestHeaders>(headers =>
                {
                    headers.Add("Authorization", $"Bearer {UserToken}");
                });

                //请求body
                var body = new JObject
                {
                    ["id"] = id
                };
                HttpResponse res = await HttpService.PostAsync(ApiUrl + "/frp/deleteTunnel", 0, body, headersAction);
                if (res.HttpResponseCode == HttpStatusCode.OK)
                {
                    var json = JObject.Parse((string)res.HttpResponseContent);
                    return ((int)json["code"], (string)json["msg"]);
                }
                return ((int)res.HttpResponseCode, $"({(int)res.HttpResponseCode}){res.HttpResponseContent}");
            }
            catch (Exception ex)
            {
                return (0, ex.Message);
            }
        }

        // 下面是创建隧道相关

        // 节点信息
        internal class NodeInfo
        {
            public int ID { get; set; }
            public string Name { get; set; }
            public string Host { get; set; }
            public string Domain { get; set; }
            public int MinPort { get; set; }
            public int MaxPort { get; set; }
            public string Remark { get; set; }
            public int Vip { get; set; }
            public string VipName { get; set; }
            public int UDP { get; set; }
            public int HTTP { get; set; }
            public int KCP { get; set; }
            public int WSS { get; set; }
            public int IsNonMainland { get; set; }
            public int NeedRealName { get; set; }
            public int Status { get; set; }
            public string Band { get; set; }
        }

        public static async Task<(int Code, List<NodeInfo> NodeList, string Msg)> GetNodeList()
        {
            HttpResponse res = await HttpService.GetAsync(ApiUrl + "/frp/nodeList", headers =>
            {
                headers.Add("Authorization", $"Bearer {UserToken}");
            }, 1);
            if (res.HttpResponseCode == HttpStatusCode.OK)
            {
                List<NodeInfo> nodes = new List<NodeInfo>();

                JObject json = JObject.Parse((string)res.HttpResponseContent);
                if (json["code"].Value<int>() != 200)
                {
                    return ((int)json["code"], null, json["msg"].ToString());
                }

                //遍历查询
                foreach (var nodeProperty in (JArray)json["data"])
                {
                    int nodeId = (int)nodeProperty["id"];
                    JObject nodeData = (JObject)nodeProperty;
                    int vip = (int?)nodeData["allow_user_group"] ?? 0;
                    nodes.Add(new NodeInfo
                    {
                        ID = nodeId,
                        Name = (string)nodeData["node"],
                        Host = nodeData["ip"]?.Type == JTokenType.Null ? null : (string)nodeData["ip"],
                        Domain = nodeData["domain"]?.Type == JTokenType.Null ? null : (string)nodeData["domain"],
                        MinPort = (int?)nodeData["min_open_port"] ?? 10000,
                        MaxPort = (int?)nodeData["max_open_port"] ?? 60000,
                        Remark = (string)nodeData["remarks"] ?? string.Empty,
                        Vip = vip,
                        VipName = (vip == 0 ? "免费节点" : vip == 1 ? "高级节点" : "超级节点"),
                        UDP = (int?)nodeData["udp_support"] ?? 0,
                        HTTP = (int?)nodeData["http_support"] ?? 0,
                        KCP = (int?)nodeData["kcp_support"] ?? 0,
                        WSS = (int?)nodeData["wss_support"] ?? 0,
                        IsNonMainland = (int?)nodeData["is_non_mainland"] ?? 0,
                        NeedRealName = (int?)nodeData["need_real_name"] ?? 0,
                        Status = (int?)nodeData["status"] ?? 0,
                        Band = nodeData["bandwidth"]?.ToString() ?? "0"
                    });
                }
                var sortedNodes = nodes.OrderBy(n => n.Vip).ToList();
                return ((int)json["code"], sortedNodes, string.Empty);
            }
            return ((int)res.HttpResponseCode, null, $"({(int)res.HttpResponseCode}){res.HttpResponseContent}");
        }

        public static async Task<(int Code, string Msg)> CreateTunnel(
            int nodeID,
            string tunnelName,
            string tunnelType,
            string tunnelRemark,
            string localIP,
            int localPort,
            int? remotePort,
            string protocol = "tcp",
            IReadOnlyList<string> bindDomains = null,
            bool autoTls = false,
            string extraConfig = null)
        {
            //请求头 token
            var headersAction = new Action<HttpRequestHeaders>(headers =>
            {
                headers.Add("Authorization", $"Bearer {UserToken}");
            });

            bool isWeb = string.Equals(tunnelType, "http", StringComparison.OrdinalIgnoreCase)
                      || string.Equals(tunnelType, "https", StringComparison.OrdinalIgnoreCase);
            bool autoTlsEnabled = string.Equals(tunnelType, "https", StringComparison.OrdinalIgnoreCase) && autoTls;

            //请求body
            var body = new JObject
            {
                ["id"] = nodeID,
                ["name"] = tunnelName,
                ["type"] = tunnelType,
                ["remarks"] = string.IsNullOrEmpty(tunnelRemark) ? "Create By MSL Client" : tunnelRemark,
                ["local_ip"] = localIP,
                ["local_port"] = localPort,
                ["auto_tls"] = autoTlsEnabled,
                ["protocol"] = protocol,
                ["use_kcp"] = protocol != null && protocol.Equals("kcp", StringComparison.OrdinalIgnoreCase),
                ["extra_config"] = string.IsNullOrWhiteSpace(extraConfig) ? JValue.CreateNull() : extraConfig,
            };

            if (!isWeb && remotePort.HasValue)
            {
                body["remote_port"] = remotePort.Value;
            }

            if (isWeb && bindDomains != null && bindDomains.Count > 1)
            {
                body["bind_domains"] = new JArray(bindDomains);
            }
            else
            {
                body["bind_domain"] = isWeb && bindDomains != null && bindDomains.Count > 0
                    ? bindDomains[0]
                    : string.Empty;
            }

            HttpResponse res = await HttpService.PostAsync(ApiUrl + "/frp/addTunnel", 0, body, headersAction);
            if (res.HttpResponseCode == HttpStatusCode.OK)
            {
                JObject jsonres = JObject.Parse((string)res.HttpResponseContent);
                if (jsonres["code"].Value<int>() == 200)
                {
                    return (200, jsonres["msg"].ToString());
                }
                else
                {
                    return (jsonres["code"].Value<int>(), jsonres["msg"].ToString());
                }
            }
            else
            {
                return ((int)res.HttpResponseCode, ExtractApiErrorMessage((int)res.HttpResponseCode, $"({(int)res.HttpResponseCode}){res.HttpResponseContent}", "创建隧道失败"));
            }
        }

        public static Task<(int Code, string Msg)> CreateTunnel(int nodeID, string tunnelName, string tunnelType, string tunnelRemark, string localIP, int localPort, int remotePort, string protocol = "tcp")
        {
            return CreateTunnel(nodeID, tunnelName, tunnelType, tunnelRemark, localIP, localPort, (int?)remotePort, protocol);
        }

        public static Task<(int Code, string Msg)> CreateTunnel(int nodeID, string tunnelName, string tunnelType, string tunnelRemark, string localIP, int localPort, int remotePort, bool useKcp)
        {
            return CreateTunnel(nodeID, tunnelName, tunnelType, tunnelRemark, localIP, localPort, (int?)remotePort, useKcp ? "kcp" : "tcp");
        }

        // 域名白名单 API
        internal class WhiteListDomainInfo
        {
            [JsonProperty("id")] public int ID { get; set; }
            [JsonProperty("domain")] public string Domain { get; set; }
        }

        public static async Task<(int Code, List<WhiteListDomainInfo> List, string Msg)> GetWhiteListDomains()
        {
            var res = await ApiGet("/frp/getWhiteListDomain");
            if (res.Code == 200 && res.Data is JArray jarr)
            {
                return (200, jarr.ToObject<List<WhiteListDomainInfo>>(), res.Msg);
            }
            return (res.Code, null, ExtractApiErrorMessage(res.Code, res.Msg, "获取白名单域名失败"));
        }

        public static async Task<(int Code, WhiteListDomainInfo Added, string Msg)> AddWhiteListDomain(string domain)
        {
            var body = new JObject
            {
                ["domain"] = domain
            };
            var res = await ApiPost("/frp/addWhiteListDomain", HttpService.PostContentType.Json, body);
            if (res.Code == 200)
            {
                return (200, res.Data?.ToObject<WhiteListDomainInfo>(), res.Msg);
            }
            return (res.Code, null, ExtractApiErrorMessage(res.Code, res.Msg, "添加白名单域名失败"));
        }

        public static async Task<(int Code, string Msg)> DeleteWhiteListDomain(int id)
        {
            var body = new JObject
            {
                ["id"] = id
            };
            var res = await ApiPost("/frp/deleteWhiteListDomain", HttpService.PostContentType.Json, body);
            return (res.Code, ExtractApiErrorMessage(res.Code, res.Msg, "删除白名单域名失败"));
        }

        // 免费子域名API
        internal class DomainDnsInfo
        {
            [JsonProperty("id")] public int ID { get; set; }
            [JsonProperty("domain_id")] public string DomainID { get; set; }
            [JsonProperty("domain")] public string DomainName { get; set; }
            [JsonProperty("name")] public string SubName { get; set; }
            [JsonProperty("record")] public string RecordValue { get; set; }
            [JsonProperty("type")] public string RecordType { get; set; }
        }

        internal class AvailableDomainInfo
        {
            [JsonProperty("id")] public int ID { get; set; }
            [JsonProperty("domain")] public string DomainName { get; set; }
            [JsonProperty("allow_types")] public string AllowTypes { get; set; }
        }


        /// <summary>获取用户的全部子域名解析列表</summary>
        public static async Task<(int Code, List<DomainDnsInfo> List, string Msg)> GetUserDnsList()
        {
            var res = await ApiGet("/domain/dns/list");
            if (res.Code == 200 && res.Data is JArray jarr)
            {
                return (200, jarr.ToObject<List<DomainDnsInfo>>(), res.Msg);
            }
            return (res.Code, null, res.Msg);
        }

        /// <summary>获取平台全部可用的根域名列表</summary>
        public static async Task<(int Code, List<AvailableDomainInfo> List, string Msg)> GetAvailableDomainList()
        {
            var res = await ApiGet("/domain/list");
            if (res.Code == 200 && res.Data is JArray jarr)
            {
                return (200, jarr.ToObject<List<AvailableDomainInfo>>(), res.Msg);
            }
            return (res.Code, null, res.Msg);
        }

        /// <summary>添加或修改解析记录 (isEdit=true 为修改，false 为添加)</summary>
        public static async Task<(int Code, string Msg)> SubmitDnsRecord(int id, int domainId, string name, string type, string record, bool isEdit)
        {
            var body = new JObject
            {
                ["id"] = id,
                ["domain_id"] = domainId,
                ["name"] = name,
                ["type"] = type,
                ["record"] = record
            };
            string route = isEdit ? "/domain/dns/edit" : "/domain/dns/add";
            var res = await ApiPost(route, HttpService.PostContentType.Json, body);
            return (res.Code, res.Msg);
        }

        // 积分商城与支付相关
        public const int PointsPerYuan = 100;

        internal class ShopGoodInfo
        {
            [JsonProperty("id")] public int ID { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("price")] public int Price { get; set; }
            [JsonProperty("originPrice")] public int? OriginPrice { get; set; }
            [JsonProperty("description")] public string Description { get; set; }
            [JsonProperty("type")] public string Type { get; set; }
            [JsonProperty("memberDay")] public int? MemberDay { get; set; }
        }

        internal class ShopProductQuote
        {
            [JsonProperty("good")] public int Good { get; set; }
            [JsonProperty("count")] public int Count { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("type")] public string Type { get; set; }
            [JsonProperty("memberType")] public int? MemberType { get; set; }
            [JsonProperty("memberDay")] public int? MemberDay { get; set; }
            [JsonProperty("totalScore")] public int TotalScore { get; set; }
            [JsonProperty("refundScore")] public int RefundScore { get; set; }
            [JsonProperty("missingScore")] public int MissingScore { get; set; }
            [JsonProperty("blockedReason")] public string BlockedReason { get; set; }

            public bool SameProduct(ShopProductQuote other)
            {
                return other != null
                    && Good == other.Good
                    && Count == other.Count
                    && Name == other.Name
                    && Type == other.Type
                    && MemberType == other.MemberType
                    && MemberDay == other.MemberDay;
            }
        }

        internal class ShopQuotesResponse
        {
            [JsonProperty("uid")] public long Uid { get; set; }
            [JsonProperty("score")] public int Score { get; set; }
            [JsonProperty("quotes")] public List<ShopProductQuote> Quotes { get; set; }
        }

        internal class RechargeOrderInfo
        {
            public string OrderId { get; set; }
            public long Uid { get; set; }
            public int Amount { get; set; }
            public string PayMethod { get; set; }
            public string PayUrl { get; set; }
        }

        internal enum RechargeCheckStatus
        {
            Unpaid,
            Crediting,
            Credited,
            Error
        }

        public static string ExtractApiErrorMessage(int code, string rawMsg, string fallback)
        {
            if (string.IsNullOrWhiteSpace(rawMsg))
            {
                return fallback;
            }

            string prefix = $"({code})";
            string candidate = rawMsg.StartsWith(prefix, StringComparison.Ordinal)
                ? rawMsg.Substring(prefix.Length).Trim()
                : rawMsg;

            if (candidate.StartsWith("{", StringComparison.Ordinal))
            {
                try
                {
                    var obj = JObject.Parse(candidate);
                    string parsed = obj["msg"]?.ToString() ?? obj["message"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(parsed))
                    {
                        return parsed;
                    }
                }
                catch
                {
                    // 非 JSON 响应体时回退到原始提示
                }
            }

            return string.IsNullOrWhiteSpace(candidate) ? fallback : rawMsg;
        }

        public static async Task<(int Code, List<ShopGoodInfo> Goods, string Msg)> GetShopGoods()
        {
            var (code, data, msg) = await ApiGet("/shop/getGoods");
            if (code == 200 && data is JArray jarr)
            {
                return (200, jarr.ToObject<List<ShopGoodInfo>>(), msg);
            }
            return (code, null, ExtractApiErrorMessage(code, msg, "获取商品列表失败"));
        }

        public static async Task<(int Code, ShopQuotesResponse Quotes, string Msg)> GetShopQuotes(int? good = null, int count = 1)
        {
            string route = good.HasValue
                ? $"/shop/buyQuote?good={good.Value}&count={count}"
                : "/shop/buyQuote";
            var (code, data, msg) = await ApiGet(route);
            if (code == 200 && data != null)
            {
                return (200, data.ToObject<ShopQuotesResponse>(), msg);
            }
            return (code, null, ExtractApiErrorMessage(code, msg, "获取商品报价失败"));
        }

        public static async Task<(int Code, string Msg, string RawMsg)> BuyShopGood(int good, int count = 1)
        {
            var body = new JObject
            {
                ["good"] = good,
                ["count"] = count
            };
            var (code, _, msg) = await ApiPost("/shop/buy", HttpService.PostContentType.Json, body);
            return (code, ExtractApiErrorMessage(code, msg, "兑换失败"), msg);
        }

        public static async Task<(int Code, RechargeOrderInfo Order, string Msg)> CreateShopPayOrder(int amount, string payMethod, long uid)
        {
            if (amount <= 0)
            {
                return (400, null, "请输入正整数充值金额");
            }
            if (uid <= 0)
            {
                return (401, null, "请先登录");
            }

            var body = new JObject
            {
                ["price"] = amount,
                ["pay"] = payMethod,
                ["device"] = "pc"
            };
            var (code, data, msg) = await ApiPost("/shop/pay", HttpService.PostContentType.Json, body);
            if (code == 200 && data != null)
            {
                var order = new RechargeOrderInfo
                {
                    OrderId = data["out_trade_no"]?.ToString(),
                    Uid = uid,
                    Amount = amount,
                    PayMethod = payMethod,
                    PayUrl = data["payUrl"]?.ToString()
                };
                if (!string.IsNullOrEmpty(order.OrderId) && !string.IsNullOrEmpty(order.PayUrl))
                {
                    return (200, order, msg);
                }
            }
            return (code, null, ExtractApiErrorMessage(code, msg, "创建支付订单失败"));
        }

        public static async Task<(RechargeCheckStatus Status, string Msg)> CheckRechargeOrder(RechargeOrderInfo order)
        {
            var (payCode, payData, payMsg) = await ApiGet($"/shop/getPayResult?order={Uri.EscapeDataString(order.OrderId)}");
            if (payCode != 200)
            {
                string cleanMsg = ExtractApiErrorMessage(payCode, payMsg, "查询支付结果失败");
                if (cleanMsg == "订单未支付")
                {
                    return (RechargeCheckStatus.Unpaid, null);
                }
                return (RechargeCheckStatus.Error, cleanMsg);
            }

            if (payData is not JArray payEntries)
            {
                return (RechargeCheckStatus.Error, "查询支付结果失败");
            }

            bool matchesOrder = payEntries.Any(entry =>
                long.TryParse(entry["uid"]?.ToString(), out long entryUid) && entryUid == order.Uid
                && string.Equals(entry["orderid"]?.ToString(), order.OrderId, StringComparison.Ordinal)
                && decimal.TryParse(entry["price"]?.ToString(), out decimal entryPrice) && entryPrice == order.Amount);
            if (!matchesOrder)
            {
                return (RechargeCheckStatus.Error, "支付订单与当前账户或金额不符");
            }

            // 支付回调会先将订单标记为已支付，随后再更新积分余额并写入积分流水
            var (ledgerCode, ledgerData, ledgerMsg) = await ApiGet("/score/usage");
            if (ledgerCode != 200)
            {
                return (RechargeCheckStatus.Error, ExtractApiErrorMessage(ledgerCode, ledgerMsg, "查询积分到账失败"));
            }
            if (ledgerData is not JArray ledgerEntries)
            {
                return (RechargeCheckStatus.Error, "查询积分到账失败");
            }

            string expectedAction = $"积分充值，订单号：{order.OrderId}";
            decimal expectedScore = order.Amount * PointsPerYuan;
            bool credited = ledgerEntries.Any(entry =>
                long.TryParse(entry["uid"]?.ToString(), out long entryUid) && entryUid == order.Uid
                && string.Equals(entry["actions"]?.ToString(), expectedAction, StringComparison.Ordinal)
                && decimal.TryParse(entry["price"]?.ToString(), out decimal entryScore) && entryScore == expectedScore);

            return (credited ? RechargeCheckStatus.Credited : RechargeCheckStatus.Crediting, null);
        }
    }


    #endregion

    #region OpenFrp Api
    internal class OpenFrpApi
    {
        private static string ApiUrl { get; } = "https://api.openfrp.net";
        public static string AuthId { get; set; }

        public static async Task<(int Code, string Msg)> Login(string authToken = null, bool save = false)
        {
            AuthId = authToken;
            // 获取用户信息！
            try
            {
                var headersAction = new Action<HttpRequestHeaders>(headers =>
                {
                    headers.Add("Authorization", AuthId);
                });
                HttpResponse res = await HttpService.PostAsync(ApiUrl + "/frp/api/getUserInfo", configureHeaders: headersAction, headerUAMode: 1);
                //Console.WriteLine(res.HttpResponseContent.ToString());
                if (res.HttpResponseCode == HttpStatusCode.OK && (bool)JObject.Parse(res.HttpResponseContent.ToString())["flag"] == true)
                {
                    if (save)
                    {
                        Config.Config.Write("OpenFrpToken", AuthId);
                    }
                    return (200, (string)res.HttpResponseContent);
                }
                else if (res.HttpResponseException != null)
                {
                    AuthId = string.Empty;
                    Exception exception = res.HttpResponseException as Exception;
                    if (exception.InnerException != null)
                        return (0, exception.InnerException.Message);
                    else
                        return (0, exception.Message);
                }
                else
                {
                    AuthId = string.Empty;
                    return (0, JObject.Parse(res.HttpResponseContent.ToString())["msg"].ToString());
                }
            }
            catch (Exception ex)
            {
                AuthId = string.Empty;
                return (0, ex.Message);
            }
        }

        public static async Task<(int Code, Dictionary<string, string> Data, string Msg)> GetUserNodes()
        {
            try
            {
                HttpResponse res = await HttpService.PostAsync(ApiUrl + "/frp/api/getUserProxies", configureHeaders: headers =>
                {
                    headers.Add("Authorization", AuthId);
                }, headerUAMode: 1);
                if (res.HttpResponseCode == HttpStatusCode.OK && (bool)JObject.Parse(res.HttpResponseContent.ToString())["flag"] == true)
                {
                    Dictionary<string, string> Nodes = new Dictionary<string, string>();
                    JObject jo = (JObject)JsonConvert.DeserializeObject(res.HttpResponseContent.ToString());
                    if (jo["data"]["list"] != null)
                    {
                        JArray jArray = JArray.Parse(jo["data"]["list"].ToString());
                        foreach (JToken node in jArray)
                        {
                            Nodes.Add(node["proxyName"].ToString(), node["id"].ToString());
                        }
                    }
                    return (200, Nodes, string.Empty);
                }
                return ((int)res.HttpResponseCode, null, res.HttpResponseCode == HttpStatusCode.OK ? JObject.Parse(res.HttpResponseContent.ToString())["msg"].ToString() : string.Empty);
            }
            catch (Exception ex)
            {
                return (0, null, ex.Message);
            }
        }

        internal class NodeInfo
        {
            public int ID { get; set; }
            public string Name { get; set; }
            public ObservableCollection<TagItem> Tags { get; set; }
            public string Host { get; set; }
            public (int,int) AllowPorts { get; set; }
            public string Remark { get; set; }
            public JObject Protocol { get; set; }
            public string Band { get; set; }
        }

        internal class TagItem
        {
            public string Text { get; set; }
            public bool IsStatusTag { get; set; }
            public int StatusCode { get; set; }
        }

        public static async Task<(bool Flag, List<NodeInfo>)> GetNodeList()
        {
            try
            {
                HttpResponse res = await HttpService.PostAsync(ApiUrl + "/frp/api/getNodeList", configureHeaders: headers =>
                {
                    headers.Add("Authorization", AuthId);
                }, headerUAMode: 1);
                if (res.HttpResponseCode == HttpStatusCode.OK && (bool)JObject.Parse(res.HttpResponseContent.ToString())["flag"] == true)
                {
                    JObject jo = (JObject)JsonConvert.DeserializeObject(res.HttpResponseContent.ToString());
                    var jArray = JArray.Parse(jo["data"]["list"].ToString());
                    List<NodeInfo> nodeInfos = new List<NodeInfo>();
                    foreach (var node in jArray)
                    {
                        nodeInfos.Add(new NodeInfo
                        {
                            ID = node["id"].Value<int>(),
                            Name = node["name"].Value<string>(),
                            Host = node["hostname"].Value<string>(),
                            AllowPorts = string.IsNullOrEmpty(node["allowPort"].ToString()) ? (10000, 99999) : 
                                (int.Parse(node["allowPort"].Value<string>().Trim('(', ')', ' ').Split(',')[0]),
                                int.Parse(node["allowPort"].Value<string>().Trim('(', ')', ' ').Split(',')[1])),
                            Remark = node["description"].Value<string>(),
                            Protocol = (JObject)node["protocolSupport"],
                            Band = node["bandwidth"].Value<string>(),
                            Tags = [.. new[]
                            { new TagItem
                                {
                                    Text = node["status"].Value<int>() == 200 ? "在线" : "离线",
                                    IsStatusTag = true,
                                    StatusCode = node["status"].Value<int>()
                                }
                            }.Concat(
                                node["group"].ToString().Split([';'],
                                StringSplitOptions.RemoveEmptyEntries).Select(
                                    s => s.Trim()).Where(s => s != "admin" && s != "dev").Select(
                                    s => new TagItem
                                    {
                                        Text = s,
                                        IsStatusTag = false,
                                        StatusCode = node["status"].Value<int>()
                                    })
                                )
                            ]
                        });
                        /*
                        if (node["port"].ToString() != "您无权查询此节点的地址" && Convert.ToInt16(node["status"]) == 200 && !Convert.ToBoolean(node["fullyLoaded"]))
                        {
                            string[] targetGroup = node["group"].ToString().Split(';');
                            string nodename = "";
                            if (node["comments"].ToString() == "")
                            {
                                nodename = $"{node["name"]}";

                            }
                            else
                            {
                                nodename = $"[{node["comments"]}]{node["name"]}";
                            }
                            Nodes.Add(nodename, node["id"].ToString());
                        }
                        */
                    }
                    return (true, nodeInfos);
                }
                return (false, null);
            }
            catch
            {
                return (false, null);
            }
        }

        public static async Task<HttpResponse> GetUserInfo()
        {
            var headersAction = new Action<HttpRequestHeaders>(headers =>
            {
                headers.Add("Authorization", AuthId);
            });
            var responseMessage = await HttpService.PostAsync(ApiUrl + "/frp/api/getUserInfo", 0, string.Empty, headersAction);
            return responseMessage;
        }

        public static async Task<(bool Success, string Msg)> CreateProxy(string type, string port, bool EnableZip, int nodeid, string remote_port, string proxy_name)
        {
            var json = new JObject()
            {
                ["node_id"] = nodeid,
                ["name"] = proxy_name,
                ["type"] = type,
                ["local_addr"] = "127.0.0.1",
                ["local_port"] = port,
                ["remote_port"] = remote_port,
                ["domain_bind"] = "",
                ["dataGzip"] = EnableZip,
                ["dataEncrypt"] = false,
                ["url_route"] = "",
                ["host_rewrite"] = "",
                ["request_from"] = "",
                ["request_pass"] = "",
                ["custom"] = ""
            };
            var res = await HttpService.PostAsync(ApiUrl + "/frp/api/newProxy", 0, json, header =>
            {
                header.Add("Authorization", AuthId);
            }, 1);

            if (res.HttpResponseCode == HttpStatusCode.OK && (bool)JObject.Parse(res.HttpResponseContent.ToString())["flag"] == true)
            {
                return (true, string.Empty);
            }
            else
            {
                return (false, res.HttpResponseCode == HttpStatusCode.OK ? JObject.Parse(res.HttpResponseContent.ToString())["msg"].ToString() : string.Empty);
            }
        }

        public static async Task<(bool Success, string Msg)> DeleteProxy(string id)
        {
            JObject json = new JObject()
            {
                ["proxy_id"] = id,
            };
            var res = await HttpService.PostAsync(ApiUrl + "/frp/api/removeProxy", 0, json, header =>
            {
                header.Add("Authorization", AuthId);
            }, 1);

            if (res.HttpResponseCode == HttpStatusCode.OK && (bool)JObject.Parse(res.HttpResponseContent.ToString())["flag"] == true)
            {
                return (true, string.Empty);
            }
            else
            {
                return (false, res.HttpResponseCode == HttpStatusCode.OK ? JObject.Parse(res.HttpResponseContent.ToString())["msg"].ToString() : string.Empty);
            }
        }
    }
    #endregion
}
