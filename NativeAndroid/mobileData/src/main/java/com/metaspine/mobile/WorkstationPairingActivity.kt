package com.metaspine.mobile

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.pm.PackageManager
import android.os.Bundle
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView
import com.journeyapps.barcodescanner.BarcodeCallback
import com.journeyapps.barcodescanner.BarcodeResult
import com.journeyapps.barcodescanner.BarcodeView
import com.journeyapps.barcodescanner.DefaultDecoderFactory
import com.google.zxing.BarcodeFormat
import com.metaspine.mobile.data.*
import kotlinx.coroutines.*

/** Offline QR camera; neither Google Play Services nor a network decoder is required. */
class WorkstationPairingActivity : Activity() {
    private lateinit var camera: BarcodeView
    private lateinit var status: TextView
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var busy = false
    private val brand by lazy { HospitalBrand(this) }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        val layout = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(24, 36, 24, 24) }
        status = TextView(this).apply { textSize = 18f; text = "连接医生端所在 Wi-Fi，扫描医院管理员展示的绑定二维码。" }
        camera = BarcodeView(this).apply { decoderFactory = DefaultDecoderFactory(listOf(BarcodeFormat.QR_CODE)) }
        layout.addView(status, LinearLayout.LayoutParams(-1, -2))
        layout.addView(camera, LinearLayout.LayoutParams(-1, 0, 1f))
        layout.addView(Button(this).apply { text = "重新扫描"; setOnClickListener { if (!busy) scan() } })
        layout.addView(Button(this).apply { text = "返回训练端"; setOnClickListener { if (!busy) finish() } })
        setContentView(layout)
        if (checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(arrayOf(Manifest.permission.CAMERA), 1)
        else scan()
    }
    private fun scan() {
        if (checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
            status.text = "需要相机权限才能扫码，请在系统应用权限中允许相机。"; return
        }
        camera.resume()
        camera.decodeSingle(object : BarcodeCallback {
            override fun barcodeResult(result: BarcodeResult) {
                camera.pause()
                try {
                    val code = PairingCode.parse(result.text)
                    val icon = brand.icon(this@WorkstationPairingActivity, code.binding)
                    AlertDialog.Builder(this@WorkstationPairingActivity).setIcon(icon)
                        .setTitle(if (icon != null) "绑定医生端" else "绑定 ${code.binding.hospitalName}")
                        .setMessage("本机将连接此医生工作站。更换工作站时，原工作站的账号与缓存会独立保留。")
                        .setNegativeButton("取消") { _, _ -> scan() }
                        .setPositiveButton("确认绑定") { _, _ -> bind(code) }.show()
                } catch (error: Exception) { status.text = error.message ?: "不是有效的绑定二维码，请重新扫描" }
            }
        })
    }
    private fun bind(code: PairingCode) {
        busy = true
        status.text = if (brand.matches(code.binding)) "正在连接医生端…" else "正在连接 ${code.binding.hospitalName}…"
        scope.launch {
            try {
                val access = withContext(Dispatchers.IO) { LocalServerDiscovery.redeem(applicationContext, code) }
                UnifiedMobileBridge.acceptWorkstation(access)
                val binding = access.binding
                val icon = brand.icon(this@WorkstationPairingActivity, binding)
                val hospital = if (icon == null) binding.hospitalName + "\n" else ""
                status.text = "绑定成功"
                AlertDialog.Builder(this@WorkstationPairingActivity).setIcon(icon).setTitle("绑定成功")
                    .setMessage("${hospital}授权编号 ${access.phoneId.takeLast(8)}\n请返回训练端注册或登录。")
                    .setPositiveButton("返回训练端") { _, _ -> finish() }.show()
            } catch (cancelled: CancellationException) { throw cancelled }
            catch (error: Exception) { status.text = error.message ?: "绑定失败，请检查 Wi-Fi 后重新扫描" }
            finally { busy = false }
        }
    }
    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode == 1) scan()
    }
    override fun onPause() { camera.pause(); super.onPause() }
    override fun onResume() { super.onResume(); if (!busy && checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) camera.resume() }
    override fun onDestroy() { scope.cancel(); super.onDestroy() }
}
