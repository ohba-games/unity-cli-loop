using System;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace io.github.hatayama.UnityCliLoop.Infrastructure
{
    internal enum BridgeTransportKind
    {
        UnixDomainSocket,
        WindowsNamedPipe
    }

    /// <summary>
    /// Represents the endpoint used by Bridge Transport communication.
    /// </summary>
    internal sealed class BridgeTransportEndpoint
    {
        public BridgeTransportKind Kind { get; }
        public string Path { get; }
        public string PipeName { get; }

        private BridgeTransportEndpoint(BridgeTransportKind kind, string path, string pipeName)
        {
            Kind = kind;
            Path = path;
            PipeName = pipeName;
        }

        public static BridgeTransportEndpoint CreateProjectIpc(string projectRoot)
        {
            Debug.Assert(!string.IsNullOrWhiteSpace(projectRoot), "projectRoot must not be empty");

            string canonicalProjectRoot = CanonicalizeProjectRoot(projectRoot);
            string endpointName = "UnityCliLoop-" + CreateEndpointHash(canonicalProjectRoot);
            if (UnityEngine.Application.platform == RuntimePlatform.WindowsEditor)
            {
                string pipeName = "uloop-" + endpointName;
                return new BridgeTransportEndpoint(
                    BridgeTransportKind.WindowsNamedPipe,
                    @"\\.\pipe\" + pipeName,
                    pipeName);
            }

            uint effectiveUserId = new UnixNativeFileSystem().GetEffectiveUserId();
            string endpointDirectory = System.IO.Path.Combine(
                UnixEndpointSecurityConstants.ParentPath,
                UnixEndpointSecurityConstants.EndpointDirectoryPrefix +
                effectiveUserId.ToString(CultureInfo.InvariantCulture));
            return new BridgeTransportEndpoint(
                BridgeTransportKind.UnixDomainSocket,
                System.IO.Path.Combine(endpointDirectory, endpointName + ".sock"),
                string.Empty);
        }

        public EndPoint CreateUnixDomainSocketEndPoint()
        {
#if ENABLE_CORECLR
            // Why reflection: the CoreCLR editor (Unity 7) compiles against the unity-4.8-api profile,
            // which places UnixDomainSocketEndPoint in System.Core, but at runtime the type only exists
            // in System.Net.Sockets, so `new UnixDomainSocketEndPoint(...)` throws TypeLoadException.
            Type endPointType = Type.GetType(
                "System.Net.Sockets.UnixDomainSocketEndPoint, System.Net.Sockets",
                throwOnError: true);
            return new UnlinkFreeEndPoint((EndPoint)Activator.CreateInstance(endPointType, Path));
#else
            return new System.Net.Sockets.UnixDomainSocketEndPoint(Path);
#endif
        }

        public string DisplayName()
        {
            return Path;
        }

        public static string CanonicalizeProjectRoot(string projectRoot)
        {
            return ProjectRootCanonicalizer.Canonicalize(projectRoot);
        }

#if ENABLE_CORECLR
        /// <summary>
        /// Hides the UnixDomainSocketEndPoint type from Socket so CoreCLR does not delete the bound path on
        /// Dispose; Stop() alone decides whether the file at that path is trusted enough to delete.
        /// </summary>
        private sealed class UnlinkFreeEndPoint : EndPoint
        {
            private readonly EndPoint _endPoint;

            public UnlinkFreeEndPoint(EndPoint endPoint)
            {
                _endPoint = endPoint;
            }

            public override System.Net.Sockets.AddressFamily AddressFamily => _endPoint.AddressFamily;

            public override SocketAddress Serialize()
            {
                return _endPoint.Serialize();
            }

            public override EndPoint Create(SocketAddress socketAddress)
            {
                return _endPoint.Create(socketAddress);
            }

            public override string ToString()
            {
                return _endPoint.ToString();
            }
        }
#endif

        private static string CreateEndpointHash(string canonicalProjectRoot)
        {
            using SHA256 sha256 = SHA256.Create();
            byte[] bytes = Encoding.UTF8.GetBytes(canonicalProjectRoot);
            byte[] hashBytes = sha256.ComputeHash(bytes);
            StringBuilder builder = new(16);
            for (int i = 0; i < 8; i++)
            {
                builder.Append(hashBytes[i].ToString("x2"));
            }

            return builder.ToString();
        }

    }
}
