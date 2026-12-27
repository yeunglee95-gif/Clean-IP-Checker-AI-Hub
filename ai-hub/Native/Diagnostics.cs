using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AIHub
{
    internal sealed class Findings
    {
        internal sealed class Entry
        {
            public readonly string State, Text;
            internal Entry(string state, string text) { State = state; Text = text; }
        }
        internal static readonly string[] Keys = {
            "core", "ipv6", "dns", "stun", "reputation",
            "anthropic", "stability", "locale", "timezone", "fingerprint"
        };
        internal static readonly string[] Names = {
            "Core process", "IPv6", "DNS", "WebRTC / STUN", "IP reputation",
            "Anthropic exits", "Exit stability", "Locale", "Time zone", "Fingerprint"
        };
        readonly Dictionary<string,Entry> rows = new Dictionary<string,Entry>();
        internal void Set(string key, string state, string text)
        {
            lock(rows) rows[key] = new Entry(state,text);
        }
        internal Entry Get(string key)
        {
            Entry result;
            lock(rows) if(rows.TryGetValue(key,out result)) return result;
            return new Entry("skip", key=="stability" ? "A tunnel IP is needed to record an exit sample." :
                "Waiting for an active tunnel, its core process and an approved US exit.");
        }
        internal string BlockingKey()
        {
            if(Get("core").State!="pass") return "core";
            return Keys.FirstOrDefault(k=>Get(k).State=="block");
        }
        internal bool Incomplete()
        {
            return Keys.Any(k=>Get(k).State=="warn" || Get(k).State=="unknown" || Get(k).State=="skip");
        }
    }

    internal static partial class Gate
    {
        static readonly string[] Sites={"claude.ai","api.anthropic.com","console.anthropic.com"};
        static bool Verified(Route route, IPAddress remote)
        {
            try
            {
                Route now=ReadRoute(new GateResult(),remote);
                return now!=null && now.Index==route.Index && now.Local.Equals(route.Local);
            }
            catch {return false;}
        }
        static string Fetch(Route route, string address, CancellationToken token)
        {
            try
            {
                if(token.IsCancellationRequested || !Verified(route,Low))return null;
                var one=new Route{Index=route.Index,Local=route.Local};
                var raw=ReadHttps(one,address,4500,token);
                return !token.IsCancellationRequested && one.Remote!=null && Verified(route,one.Remote) ? raw : null;
            } catch {return null;}
        }

        static string FetchRetry(Route route, string address, CancellationToken token)
        {
            string raw = Fetch(route, address, token);
            if (raw != null || token.IsCancellationRequested) return raw;
            // One retry after a brief pause avoids turning a single dropped request into a warning.
            if (token.WaitHandle.WaitOne(250)) return null;
            return Fetch(route, address, token);
        }

        // Route-bound fetch used by the DNS leak probe. It keeps the same tunnel
        // verification as Fetch, accepts an optional JSON POST body (needed to
        // open a Cleanip probe session) and never throws into the probe task.
        static string ProbeFetch(Route route, string address, string postBody, CancellationToken token, int timeout, int maxLength)
        {
            try
            {
                if (token.IsCancellationRequested || !Verified(route, Low)) return null;
                if (timeout < 500) timeout = 500;
                if (timeout > 8000) timeout = 8000;
                if (maxLength < 1024) maxLength = 1024;
                if (maxLength > 262144) maxLength = 262144;
                var one = new Route { Index = route.Index, Local = route.Local };
                string raw = ReadHttps(one, address, postBody, timeout, maxLength, token);
                return !token.IsCancellationRequested && one.Remote != null && Verified(route, one.Remote) ? raw : null;
            }
            catch (Exception) { return null; }
        }

        static void Reputation(GateResult r, string body)
        {
            const string k="reputation";
            r.Details.Set(k,"unknown","IPQuery did not return a complete classification.");
            if(String.IsNullOrWhiteSpace(body))return;
            try
            {
                var root=new JavaScriptSerializer{MaxJsonLength=32768}.DeserializeObject(body) as Dictionary<string,object>;
                object ip,field,region;
                IPAddress parsed;
                if(root==null||!root.TryGetValue("ip",out ip)||!IPAddress.TryParse(ip as string,out parsed))return;
                if(parsed.ToString()!=r.Ip){
                    r.Details.Set(k,"block","IPQuery reported a different exit from the initial HTTPS check.");return;
                }
                // Share the exit's ASN, network type and country with the DNS
                // check so it does not repeat the same IPQuery request.
                Probe.RememberIpQuery(parsed.ToString(),body);
                if(!root.TryGetValue("risk",out field))return;
                var risk=field as Dictionary<string,object>;
                if(risk==null)return;
                string[] keys={"is_vpn","is_proxy","is_datacenter","is_mobile","is_tor"};
                string[] labels={"VPN","proxy","hosting","mobile","Tor"};
                var hits=new List<string>();
                bool partial=false;
                for(int i=0;i<keys.Length;i++){
                    object value;
                    if(!risk.TryGetValue(keys[i],out value)||!(value is bool)) { partial=true;continue; }
                    if((bool)value)hits.Add(labels[i]);
                }
                var location=root.TryGetValue("location",out region)?region as Dictionary<string,object>:null;
                object country;
                if(location==null||!location.TryGetValue("country_code",out country)||
                    !(country is string)||((string)country).Length!=2)partial=true;
                else if((string)country!="US")hits.Add("non-US location");
                if(hits.Count>0)r.Details.Set(k,"block","IPQuery classification: "+String.Join(", ",hits)+". This is a provider estimate.");
                else if(!partial)r.Details.Set(k,"pass","IPQuery reports a US address with no proxy, VPN, hosting, mobile or Tor flags.");
            }catch(Exception){ /* Unreadable or partial data stays unverified. */ }
        }

        static void CompareTraces(GateResult r,string[] replies)
        {
            var missing=new List<string>();
            var different=new List<string>();
            for(int i=0;i<Sites.Length;i++){
                string line=(replies[i]??"").Split('\n').FirstOrDefault(l=>l.StartsWith("ip=",StringComparison.Ordinal));
                IPAddress ip;
                if(line==null||!IPAddress.TryParse(line.Substring(3).Trim(),out ip))missing.Add(Sites[i]);
                else if(ip.ToString()!=r.Ip)different.Add(Sites[i]);
            }
            if(different.Count>0)r.Details.Set("anthropic","block","Different exit reported by "+String.Join(", ",different)+".");
            else if(missing.Count>0)r.Details.Set("anthropic","unknown","No valid trace from "+String.Join(", ",missing)+".");
            else r.Details.Set("anthropic","pass","All three traces match: claude.ai, api.anthropic.com and console.anthropic.com.");
        }

        static void MoreChecks(GateResult r,Route route,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Func<IPAddress,bool> safe=ip=>!token.IsCancellationRequested && Verified(route,ip) &&
                                          !token.IsCancellationRequested;
            var traces=new string[Sites.Length];
            var jobs=new List<Task>();
            GateFetch dnsFetch=new GateFetch((url,body,ct,timeout,max)=>ProbeFetch(route,url,body,ct,timeout,max));
            jobs.Add(Task.Run(()=>Probe.Dns(r,route.Local,safe,dnsFetch,token),token));
            jobs.Add(Task.Run(()=>Probe.Stun(r,route.Local,safe),token));
            jobs.Add(Task.Run(()=>Reputation(r,FetchRetry(route,"https://api.ipquery.io/?format=json",token)),token));
            for(int i=0;i<Sites.Length;i++){
                int n=i;
                jobs.Add(Task.Run(()=>{traces[n]=FetchRetry(route,"https://"+Sites[n]+"/cdn-cgi/trace",token);},token));
            }
            Task.WaitAll(jobs.ToArray(),token);
            token.ThrowIfCancellationRequested();
            CompareTraces(r,traces);
            if(Snapshot(r,route,token)==null)return;
            string blocked=r.Details.BlockingKey();
            if(blocked!=null){r.Reason=r.Details.Get(blocked).Text;return;}
            token.ThrowIfCancellationRequested();
            r.Pass=true;
            r.Reason=r.Details.Incomplete()?"Required checks passed. Review the warnings or unavailable results below.":
                "Your approved US exit was verified. Select an app to check again and open it.";
        }
    }
}
