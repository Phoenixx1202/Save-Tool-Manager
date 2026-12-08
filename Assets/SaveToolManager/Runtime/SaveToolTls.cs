using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SaveToolManager
{
    // Same explicit-CA path as Spectrum. Unity 2021 PS5 cannot safely use
    // unitytls_x509verify_default_ca. Keep chain, hostname and validity checks.
    public static class SaveToolTls
    {
        public static bool Ready {get;private set;}
        public static int RootCount {get;private set;}
        public static string Failure {get;private set;}
        public static void Initialize()
        {
            if(Ready)return;
            try{
                var asset=Resources.Load<TextAsset>("SaveToolTrustRoots");
                if(!asset)throw new IOException("Bundled CA roots missing");
                var roots=new X509CertificateCollection();
                foreach(Match match in Regex.Matches(asset.text,"-----BEGIN CERTIFICATE-----(.*?)-----END CERTIFICATE-----",RegexOptions.Singleline))
                    roots.Add(new X509Certificate(Convert.FromBase64String(match.Groups[1].Value)));
                if(roots.Count==0)throw new IOException("Bundled CA roots empty");
                var type=Type.GetType("Mono.Security.Interface.MonoTlsSettings, Mono.Security",true);
                const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic;
                var settings=type.GetProperty("DefaultSettings",flags|BindingFlags.Static).GetValue(null);
                var anchors=type.GetProperty("TrustAnchors",flags|BindingFlags.Instance);
                anchors.SetValue(settings,roots);
                var copy=type.GetMethod("CopyDefaultSettings",flags|BindingFlags.Static).Invoke(null,null);
                var copied=anchors.GetValue(copy) as X509CertificateCollection;
                if(copied==null||copied.Count!=roots.Count)throw new IOException("TLS trust roots were not retained");
                RootCount=roots.Count;Ready=true;Failure=null;
            }catch(Exception e){Failure=e.GetBaseException().Message;Ready=false;}
        }
        public static void EnsureReady()
        {
            if(!Ready)throw new System.Security.Authentication.AuthenticationException("Explicit CA initialization failed: "+Failure);
        }
    }
}
