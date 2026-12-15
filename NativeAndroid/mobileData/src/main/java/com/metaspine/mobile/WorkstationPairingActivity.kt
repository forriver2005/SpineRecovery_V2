package com.metaspine.mobile

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.pm.PackageManager
import android.os.Bundle
import android.util.TypedValue
import android.view.Gravity
import android.widget.Button
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import com.metaspine.mobile.unified.R
import com.journeyapps.barcodescanner.BarcodeCallback
import com.journeyapps.barcodescanner.BarcodeResult
import com.journeyapps.barcodescanner.BarcodeView
import com.journeyapps.barcodescanner.DefaultDecoderFactory
import com.google.zxing.BarcodeFormat
import com.metaspine.mobile.data.*
import kotlinx.coroutines.*
import kotlin.math.roundToInt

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
        val root = FrameLayout(this)
        NativePageMetrics.fitSystemBars(window, root)
        status = TextView(this).apply {
            gravity = Gravity.CENTER_VERTICAL
            text = "连接医生端所在 Wi-Fi，扫描医院管理员展示的绑定二维码。"
        }
        camera = BarcodeView(this).apply { decoderFactory = DefaultDecoderFactory(listOf(BarcodeFormat.QR_CODE)) }
        val retry = Button(this).apply { text = "重新扫描"; setOnClickListener { if (!busy) scan() } }
        val back = Button(this).apply { text = "返回训练端"; setOnClickListener { if (!busy) finish() } }
        val layout = object : LinearLayout(this) {
            private var measuredPageWidth = -1

            override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
                val width = MeasureSpec.getSize(widthMeasureSpec)
                if (width > 0 && width != measuredPageWidth) {
                    measuredPageWidth = width
                    applyDimensions(NativePageMetrics.scale(width))
                }
                super.onMeasure(widthMeasureSpec, heightMeasureSpec)
            }

            private fun applyDimensions(scale: Float) {
                val side = (NativePageMetrics.SIDE * scale).roundToInt()
                setPadding(side, (16 * scale).roundToInt(), side, (NativePageMetrics.BOTTOM * scale).roundToInt())
                status.minHeight = (NativePageMetrics.HEADER * scale).roundToInt()
                status.setTextSize(TypedValue.COMPLEX_UNIT_PX, 18 * scale)
                val buttonHeight = (NativePageMetrics.BUTTON * scale).roundToInt()
                retry.layoutParams.height = buttonHeight
                back.layoutParams.height = buttonHeight
            }
        }.apply { orientation = LinearLayout.VERTICAL }
        layout.addView(status, LinearLayout.LayoutParams(-1, -2))
        layout.addView(camera, LinearLayout.LayoutParams(-1, 0, 1f))
        layout.addView(retry)
        layout.addView(back)
        root.addView(layout, -1, -1)
        setContentView(root)
        if (checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(arrayOf(Manifest.permission.CAMERA), 1)
        else scan()
    }
    private fun pairingDialog(title: String, binding: WorkstationBinding): AlertDialog.Builder {
        val activity = this
        val crest = brand.icon(activity, binding)
        val unit = resources.displayMetrics.density
        val size = (36 * unit).toInt()
        val gap = (8 * unit).toInt()
        val header = LinearLayout(activity).apply {
            gravity = Gravity.CENTER_VERTICAL
            layoutDirection = LinearLayout.LAYOUT_DIRECTION_LTR
            setPadding(3 * gap, 2 * gap, 3 * gap, 0)
            addView(ImageView(activity).apply {
                setImageResource(R.drawable.beihang)
                contentDescription = "北京航空航天大学"
            }, size, size)
            if (crest != null) addView(ImageView(activity).apply {
                setImageDrawable(crest)
                contentDescription = binding.hospitalName
            }, LinearLayout.LayoutParams(size, size).apply { leftMargin = gap })
            addView(TextView(activity).apply {
                text = title
                textSize = 19f
                setPadding(2 * gap, 0, 0, 0)
            })
        }
        return AlertDialog.Builder(activity).setCustomTitle(header)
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
                    val title = if (brand.matches(code.binding)) "绑定医生端" else "绑定 ${code.binding.hospitalName}"
                    pairingDialog(title, code.binding)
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
                val hospital = if (brand.matches(binding)) "" else binding.hospitalName + "\n"
                status.text = "绑定成功"
                pairingDialog("绑定成功", binding)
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
