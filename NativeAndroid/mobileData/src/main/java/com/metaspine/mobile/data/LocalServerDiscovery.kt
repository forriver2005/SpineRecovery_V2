package com.metaspine.mobile.data

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.os.SystemClock
import org.json.JSONObject
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.HttpURLConnection
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.SocketTimeoutException
import java.net.URL
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.Collections
import java.util.WeakHashMap
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager

/**
 * The stored hospital origins remain stable. Only the transport endpoint follows Wi-Fi changes.
 * Discovery never carries patient data; every resulting connection verifies the preconfigured
 * server certificate before transmitting HTTP headers, tokens or request bodies.
 */
object LocalServerDiscovery {
    @Volatile private var resolver: Resolver? = null
    @Volatile var binding: WorkstationBinding? = null
        private set
    val isEnabled: Boolean get() = true

    private fun configuredResolver(): Resolver = checkNotNull(resolver) { "请先扫码绑定医生端" }

    @Synchronized fun initialize(context: Context) {
        resolver?.close()
        val saved = WorkstationBinding.read(context)
        val token = saved?.let { WorkstationBinding.token(context, it) }
        binding = saved?.takeIf { token != null }
        resolver = binding?.let { Resolver(context.applicationContext, it.trust, it.origin, token) }
    }

    @Synchronized internal fun authorizationLost(connection: HttpURLConnection) {
        val current = resolver ?: return
        if (current.connectionKey(connection) == null) return
        binding?.let { WorkstationBinding.forgetToken(current.context, it) }
        binding = null
        resolver = null
        current.close()
    }

    fun openConnection(url: URL): HttpURLConnection =
        configuredResolver().open(url)

    fun redeem(context: Context, code: PairingCode): AuthorizedWorkstation {
        val installationId = PatientCredentials.installationId(WorkstationStorageContext(context, code.binding.workstationId))
        val candidate = Resolver(context.applicationContext, code.binding.trust, code.binding.origin)
        val connection = candidate.open(URL(code.binding.origin + "/api/patient/workstation-pair"))
        try {
            connection.requestMethod = "POST"
            connection.connectTimeout = 10000
            connection.readTimeout = 10000
            connection.doOutput = true
            connection.setRequestProperty("Content-Type", "application/json")
            connection.outputStream.use { it.write(JSONObject().put("token", code.token)
                .put("installationId", installationId).put("authorizationVersion", 2)
                .put("deviceName", "${android.os.Build.MANUFACTURER} ${android.os.Build.MODEL}").toString().toByteArray()) }
            val status = connection.responseCode
            val stream = if (status == 200) connection.inputStream else connection.errorStream
            val bytes = stream?.use { input ->
                val out = java.io.ByteArrayOutputStream()
                val buffer = ByteArray(1024)
                while (out.size() <= 8192) {
                    val count = input.read(buffer)
                    if (count < 0) break
                    out.write(buffer, 0, count)
                }
                out.toByteArray()
            } ?: byteArrayOf()
            require(bytes.size <= 8192) { "医生端响应过长" }
            val json = JSONObject(String(bytes, Charsets.UTF_8))
            check(status == 200 && json.optInt("code", -1) == 0) { json.optString("message", "绑定失败，请重新扫码") }
            val data = json.getJSONObject("data")
            val result = WorkstationBinding.parse(data)
            check(result == code.binding) { "医生端身份与二维码不一致" }
            val token = data.optString("phoneToken")
            check(token.matches(Regex("[A-Za-z0-9_-]{43}"))) { "请先升级医生端，再扫码绑定" }
            return AuthorizedWorkstation(result, token, data.getString("phoneId"))
        } finally { connection.disconnect(); candidate.close() }
    }

    fun validateConnection(connection: HttpURLConnection) { resolver?.validate(connection) }
    fun invalidateConnection(connection: HttpURLConnection) { resolver?.invalidate(connection) }

    internal class PoseConnection(val uri: java.net.URI, val socket: javax.net.ssl.SSLSocket,
                                  val current: () -> Boolean)

    internal fun connectPose(): PoseConnection = configuredResolver().connectPose()

    private data class WifiSnapshot(val network: Network, val host: String, val prefix: Int) {
        val key: String get() = "${network.networkHandle}|$host/$prefix"
    }
    private data class Endpoint(val candidate: LocalServerCandidate, val wifi: WifiSnapshot,
                                val epoch: Long, val checkedAt: Long)

    private class Resolver(val context: Context, private val trust: LocalServerTrust, private val origin: String,
                           private val phoneToken: String? = null) {
        @Volatile private var closed = false
        fun close() {
            closed = true
            synchronized(connections) { connections.keys.toList().forEach { it.disconnect() }; connections.clear() }
        }
        private val connectivity = context.getSystemService(ConnectivityManager::class.java)
        private val connections = Collections.synchronizedMap(WeakHashMap<HttpURLConnection, Endpoint>())
        private val lock = Any()
        private val discoveryLock = Any()
        private var epoch = 1L
        private var networkKey: String? = null
        private var endpoint: Endpoint? = null
        private val ssl = SSLContext.getInstance("TLS").apply {
            init(null, arrayOf<X509TrustManager>(object : X509TrustManager {
                override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) {
                    throw CertificateException("Client certificates are not supported")
                }
                override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
                override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
                    val leaf = chain?.firstOrNull() ?: throw CertificateException("服务器证书缺失")
                    leaf.checkValidity()
                    if (!trust.acceptsCertificate(leaf.encoded)) throw CertificateException("不是已配置的本地服务器")
                }
            }), SecureRandom())
        }

        private fun wifi(): WifiSnapshot? {
            val networks = connectivity.allNetworks.toList().sortedByDescending { it == connectivity.activeNetwork }
            for (network in networks) {
                val capabilities = connectivity.getNetworkCapabilities(network) ?: continue
                if (!capabilities.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) ||
                    capabilities.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) continue
                val link = connectivity.getLinkProperties(network) ?: continue
                for (address in link.linkAddresses) {
                    val host = (address.address as? Inet4Address)?.hostAddress ?: continue
                    if (LocalServerProtocol.privateIpv4(host) && address.prefixLength in 1..30)
                        return WifiSnapshot(network, host, address.prefixLength)
                }
            }
            return null
        }

        private fun observe(): WifiSnapshot? {
            val current = wifi()
            synchronized(lock) {
                if (networkKey != current?.key) {
                    networkKey = current?.key
                    endpoint = null
                    epoch++
                }
            }
            return current
        }

        private fun pinnedConnection(url: URL, wifi: WifiSnapshot): HttpsURLConnection {
            check(url.protocol == "https" && url.port == LocalServerProtocol.PORT)
            return (wifi.network.openConnection(url) as HttpsURLConnection).apply {
                sslSocketFactory = ssl.socketFactory
                hostnameVerifier = javax.net.ssl.HostnameVerifier { _, session ->
                    runCatching { trust.acceptsCertificate(session.peerCertificates.first().encoded) }.getOrDefault(false)
                }
                instanceFollowRedirects = false
                useCaches = false
            }
        }

        private fun probe(candidate: LocalServerCandidate, wifi: WifiSnapshot, timeout: Int): Boolean {
            val connection = pinnedConnection(URL("https", candidate.host, candidate.port, "/api/service-identity"), wifi)
            return try {
                connection.connectTimeout = timeout
                connection.readTimeout = timeout
                if (connection.responseCode != 200) return false
                val bytes = connection.inputStream.use { input ->
                    val buffer = java.io.ByteArrayOutputStream()
                    val chunk = ByteArray(1024)
                    while (true) {
                        val count = input.read(chunk)
                        if (count < 0) break
                        require(buffer.size() + count <= 8192)
                        buffer.write(chunk, 0, count)
                    }
                    buffer.toByteArray()
                }
                trust.matchesIdentity(bytes)
            } catch (_: Exception) { false }
            finally { connection.disconnect() }
        }

        private fun discover(wifi: WifiSnapshot): LocalServerCandidate {
            val nonce = ByteArray(16).also { SecureRandom().nextBytes(it) }.joinToString("") { "%02x".format(it) }
            val request = LocalServerProtocol.request(nonce)
            val broadcasts = setOf(LocalServerProtocol.broadcast(wifi.host, wifi.prefix), "255.255.255.255")
            val deadline = SystemClock.elapsedRealtime() + 4000L
            val tried = mutableSetOf<String>()
            DatagramSocket(null).use { socket ->
                socket.reuseAddress = true
                socket.bind(InetSocketAddress(0))
                wifi.network.bindSocket(socket)
                socket.broadcast = true
                socket.soTimeout = 250
                var nextBroadcast = 0L
                while (SystemClock.elapsedRealtime() < deadline) {
                    if (observe()?.key != wifi.key) throw IOException("Wi-Fi 已变化，请重试")
                    val now = SystemClock.elapsedRealtime()
                    if (now >= nextBroadcast) {
                        for (address in broadcasts) runCatching {
                            socket.send(DatagramPacket(request, request.size, InetAddress.getByName(address), LocalServerProtocol.PORT))
                        }
                        nextBroadcast = now + 800L
                    }
                    val packet = DatagramPacket(ByteArray(LocalServerProtocol.MAX_PACKET_BYTES + 1),
                        LocalServerProtocol.MAX_PACKET_BYTES + 1)
                    try { socket.receive(packet) } catch (_: SocketTimeoutException) { continue }
                    val source = packet.address.hostAddress ?: continue
                    val candidate = LocalServerProtocol.parseCandidate(packet.data.copyOf(packet.length),
                        nonce, source, wifi.host, wifi.prefix, trust) ?: continue
                    if (tried.size >= 6 || !tried.add(candidate.host)) continue
                    val remaining = (deadline - SystemClock.elapsedRealtime()).coerceAtMost(1_500L).toInt()
                    if (remaining > 0 && probe(candidate, wifi, remaining)) return candidate
                }
            }
            throw IOException("未在当前 Wi-Fi 找到已配置的服务器，请确认电脑服务已启动且两端连接同一网络")
        }

        private fun resolve(requestOrigin: String): Endpoint = synchronized(discoveryLock) {
            check(!closed && requestOrigin == origin) { "当前账号未授权连接此医院，请重新登录" }
            val current = observe() ?: throw IOException("请先连接服务器所在的 Wi-Fi")
            val old = synchronized(lock) { endpoint }?.takeIf { it.wifi.key == current.key }
            if (old != null && SystemClock.elapsedRealtime() - old.checkedAt < 15_000)
                return@synchronized old
            val candidate = old?.candidate?.takeIf { probe(it, current, 1_500) } ?: discover(current)
            if (observe()?.key != current.key) throw IOException("Wi-Fi 已变化，请重试")
            synchronized(lock) {
                if (old?.candidate != candidate) epoch++
                Endpoint(candidate, current, epoch, SystemClock.elapsedRealtime()).also { endpoint = it }
            }
        }

        fun connectPose(): PoseConnection {
            val endpointNow = resolve(origin)
            val target = LocalServerProtocol.physicalUrl(URL(origin + "/api/training/live-pose"), endpointNow.candidate)
            val transport = endpointNow.wifi.network.socketFactory.createSocket()
            try {
                transport.connect(java.net.InetSocketAddress(target.host, target.port), 2500)
                transport.tcpNoDelay = true
                val pinned = ssl.socketFactory.createSocket(transport, target.host, target.port, true) as javax.net.ssl.SSLSocket
                pinned.soTimeout = 3000
                pinned.startHandshake()
                check(trust.acceptsCertificate(pinned.session.peerCertificates.first().encoded))
                pinned.soTimeout = 0
                val uri = java.net.URI("wss", null, target.host, target.port, target.path, null, null)
                return PoseConnection(uri, pinned) {
                    !closed && observe()?.key == endpointNow.wifi.key && synchronized(lock) { epoch == endpointNow.epoch }
                }
            } catch (e: Exception) {
                transport.close()
                throw e
            }
        }

        fun open(url: URL): HttpURLConnection {
            val captured = resolve(LocalServerProtocol.origin(url))
            val connection = pinnedConnection(LocalServerProtocol.physicalUrl(url, captured.candidate), captured.wifi)
            if (phoneToken != null && (url.path.startsWith("/api/patient/") || url.path.startsWith("/api/training/")))
                connection.setRequestProperty("X-MetaSpine-Phone", phoneToken)
            connections[connection] = captured
            validate(connection)
            return connection
        }

        fun validate(connection: HttpURLConnection) {
            val captured = connections[connection] ?: return
            val current = observe()
            if (closed || current?.key != captured.wifi.key || synchronized(lock) { epoch != captured.epoch }) {
                connection.disconnect()
                throw IOException("网络连接已变化，请重试；本地数据已保留")
            }
        }

        fun connectionKey(connection: HttpURLConnection): Any? =
            connections[connection]?.let { this to it.epoch }

        fun invalidate(connection: HttpURLConnection) {
            val captured = connections.remove(connection) ?: return
            synchronized(lock) {
                if (endpoint?.epoch == captured.epoch) {
                    endpoint = null
                    epoch++
                }
            }
        }
    }
}
