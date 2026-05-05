using Microsoft.AspNetCore.Mvc;
using System.Net;
using System.Net.NetworkInformation;

namespace AzureLBApiTesting.Controllers
{
    [ApiController]
    [Route("api/lb")]
    public class LoadBalancerTestController : ControllerBase
    {
        // Per-instance counters (in-memory, reset on restart). Each backend VM/instance
        // will keep its own count, which helps visualize LB distribution.
        private static long _requestCount;
        private static readonly DateTime _startedAtUtc = DateTime.UtcNow;
        private static readonly string _instanceId = Guid.NewGuid().ToString("N")[..8];

        private readonly ILogger<LoadBalancerTestController> _logger;

        public LoadBalancerTestController(ILogger<LoadBalancerTestController> logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// Lightweight ping. Call this continuously from your load tool.
        /// Response identifies which backend server handled the request.
        /// </summary>
        [HttpGet("ping")]
        public IActionResult Ping()
        {
            var count = Interlocked.Increment(ref _requestCount);
            var hostName = Dns.GetHostName();
            var privateIp = GetPrivateIp();

            _logger.LogInformation(
                "LB ping #{Count} served by {Host} ({Ip}) instance {Instance}",
                count, hostName, privateIp, _instanceId);

            return Ok(new
            {
                InstanceId = _instanceId,
                HostName = hostName,
                PrivateIp = privateIp,
                ClientIp = HttpContext.Connection.RemoteIpAddress?.ToString(),
                RequestCount = count,
                UtcNow = DateTime.UtcNow,
                ProcessId = Environment.ProcessId,
                OS = Environment.OSVersion.ToString()
            });
        }

        /// <summary>
        /// Same as ping but returns plain text – easiest to eyeball when
        /// hammering the endpoint from curl / PowerShell / ab / hey / k6.
        /// </summary>
        [HttpGet("whoami")]
        public ContentResult WhoAmI()
        {
            var count = Interlocked.Increment(ref _requestCount);
            var host = Dns.GetHostName();
            return Content(
                $"Server={host} | Instance={_instanceId} | Count={count} | UtcNow={DateTime.UtcNow:O}",
                "text/plain");
        }

        /// <summary>
        /// Health-probe friendly endpoint for the Azure Load Balancer health probe.
        /// Always returns 200 OK with a tiny body.
        /// </summary>
        [HttpGet("health")]
        public IActionResult Health() => Ok("Healthy");

        /// <summary>
        /// Simulates latency so you can see LB behavior when one instance gets slower.
        /// Pass ?ms=200 to delay the response.
        /// </summary>
        [HttpGet("work")]
        public async Task<IActionResult> Work([FromQuery] int ms = 100)
        {
            ms = Math.Clamp(ms, 0, 10_000);
            await Task.Delay(ms);
            var count = Interlocked.Increment(ref _requestCount);
            return Ok(new
            {
                Worked = $"{ms}ms",
                InstanceId = _instanceId,
                HostName = Dns.GetHostName(),
                PrivateIp = GetPrivateIp(),
                RequestCount = count,
                UtcNow = DateTime.UtcNow
            });
        }

        /// <summary>
        /// Per-instance stats since startup – useful to compare distribution
        /// after a load run.
        /// </summary>
        [HttpGet("stats")]
        public IActionResult Stats() => Ok(new
        {
            InstanceId = _instanceId,
            HostName = Dns.GetHostName(),
            PrivateIp = GetPrivateIp(),
            StartedAtUtc = _startedAtUtc,
            UptimeSeconds = (DateTime.UtcNow - _startedAtUtc).TotalSeconds,
            TotalRequests = Interlocked.Read(ref _requestCount)
        });

        private static string GetPrivateIp()
        {
            try
            {
                return NetworkInterface
                    .GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                                n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                    .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    .Select(a => a.Address.ToString())
                    .FirstOrDefault() ?? "unknown";
            }
            catch { return "unknown"; }
        }
    }
}