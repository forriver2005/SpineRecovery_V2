package com.metaspine.model;

import android.content.Context;
import android.util.Log;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.zip.ZipEntry;
import java.util.zip.ZipFile;

/** Owns the bundled inference process for the lifetime of the Android app. */
public final class PackagedModelRuntime {
    private static final String TAG = "FiveImuModel";
    private static final String ASSET = "fiveimu-runtime-v7.tgz";
    private static final int PORT = 21202;
    private static volatile Process child;
    private static volatile String state = "尚未启动";
    private static Thread starter;

    private PackagedModelRuntime() {}

    public static synchronized void start(Context context) {
        if ((starter != null && starter.isAlive()) || (child != null && child.isAlive())) return;
        Context app = context.getApplicationContext();
        state = "正在初始化手机模型";
        starter = new Thread(() -> launch(app), TAG);
        starter.start();
    }

    public static String status() {
        if ("ready".equals(state) && (child == null || !child.isAlive()))
            return "模型进程已停止，可重新启动";
        return state;
    }

    private static void launch(Context app) {
        File root = new File(app.getNoBackupFilesDir(), "fiveimu-runtime-v7");
        File log = new File(app.getFilesDir(), "fiveimu-model.log");
        try {
            if (!root.isDirectory() && !root.mkdirs()) throw new IOException("Cannot create " + root);
            File installed = new File(root, ".installed");
            String version = modelAssetVersion(app);
            boolean unpackRequired = !installed.isFile()
                    || !version.equals(new String(Files.readAllBytes(installed.toPath()), StandardCharsets.UTF_8));
            if (unpackRequired) {
                state = "正在解包手机模型";
                unpack(app, root, log);
            }
            File compatibleLibc = new File(root, ".android-libc-v1");
            if (unpackRequired || !compatibleLibc.isFile()) {
                try (InputStream from = app.getAssets().open("fiveimu-libc-v1.bin");
                     OutputStream to = new FileOutputStream(new File(root, "lib/aarch64-linux-gnu/libc.so.6"))) {
                    copy(from, to);
                }
                Files.write(compatibleLibc.toPath(), new byte[0]);
            }
            if (unpackRequired) Files.write(installed.toPath(), version.getBytes(StandardCharsets.UTF_8));
            File loader = new File(app.getApplicationInfo().nativeLibraryDir, "libfiveimu_loader.so");
            String libraryPath = new File(root, "lib/aarch64-linux-gnu") + ":" +
                    new File(root, "usr/lib/aarch64-linux-gnu");
            ProcessBuilder command = new ProcessBuilder(loader.getAbsolutePath(), "--library-path",
                    libraryPath, new File(root, "python/bin/python3.11").getAbsolutePath(), "-u",
                    new File(root, "model_pose_runtime.py").getAbsolutePath(),
                    "--control-port", Integer.toString(PORT));
            command.directory(root);
            command.environment().put("PYTHONHOME", new File(root, "python").getAbsolutePath());
            command.environment().put("PYTHONPATH", new File(root, "site").getAbsolutePath());
            command.environment().put("PYTHONUTF8", "1");
            command.environment().put("OPENBLAS_NUM_THREADS", "1");
            command.environment().put("OMP_NUM_THREADS", "1");
            command.environment().put("GLIBC_TUNABLES", "glibc.pthread.rseq=0");
            command.environment().put("LD_PRELOAD",
                    new File(app.getApplicationInfo().nativeLibraryDir, "libfiveimu_compat.so").getAbsolutePath());
            state = "正在启动手机模型";
            child = command.redirectErrorStream(true).redirectOutput(log).start();
            for (int attempt = 0; attempt < 240 && child.isAlive(); attempt++) {
                try (Socket probe = new Socket()) {
                    probe.connect(new InetSocketAddress("127.0.0.1", PORT), 250);
                    state = "ready";
                    Log.i(TAG, "Packaged model listening on " + PORT);
                    return;
                } catch (IOException retry) {
                    Thread.sleep(500);
                }
            }
            throw new IOException((child.isAlive() ? "Model did not open its control socket"
                    : "Model exited with status " + child.exitValue()) + ". See " + log);
        } catch (Exception failure) {
            if (child != null && child.isAlive()) child.destroy();
            state = "error";
            Log.e(TAG, "Could not start packaged model", failure);
        }
    }

    private static String modelAssetVersion(Context app) throws IOException {
        try (ZipFile apk = new ZipFile(app.getApplicationInfo().sourceDir)) {
            ZipEntry asset = apk.getEntry("assets/" + ASSET);
            if (asset == null) throw new IOException("Missing bundled model " + ASSET);
            return Long.toHexString(asset.getCrc()) + "-" + asset.getSize();
        }
    }

    private static void unpack(Context app, File root, File log) throws Exception {
        Process tar = new ProcessBuilder("/system/bin/tar", "-xzf", "-", "-C",
                root.getAbsolutePath()).redirectErrorStream(true).redirectOutput(log).start();
        try (InputStream from = app.getAssets().open(ASSET); OutputStream to = tar.getOutputStream()) {
            copy(from, to);
        } catch (IOException failure) {
            tar.destroy();
            throw failure;
        }
        if (tar.waitFor() != 0) throw new IOException("Could not unpack the bundled model. See " + log);
    }

    private static void copy(InputStream from, OutputStream to) throws IOException {
        byte[] buffer = new byte[256 * 1024];
        int length;
        while ((length = from.read(buffer)) != -1) to.write(buffer, 0, length);
    }
}
