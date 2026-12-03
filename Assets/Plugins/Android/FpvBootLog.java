package com.fpvsim;

import android.content.ContentProvider;
import android.content.ContentValues;
import android.content.Context;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStreamReader;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

/**
 * Boot logger that runs BEFORE Unity: Android creates content providers when the app process
 * starts, ahead of any activity. It records this process's own logcat (apps may read their own
 * log without any permission) - Unity engine messages, OpenXR, Vulkan, Java exceptions, native
 * crash lines - into files/logs/questfpv_logcat.txt and mirrors it every 3 s to
 * Download/QuestFPV/questfpv_logcat.txt (MediaStore, no permission). So even a start that hangs
 * on the Quest loading dots leaves a readable log. No network, no developer mode.
 */
public final class FpvBootLog extends ContentProvider {
    private static final String NAME = "questfpv_logcat.txt";
    private static final long MAX_BYTES = 3L * 1024 * 1024;

    @Override public boolean onCreate() {
        final Context ctx = getContext();
        if (ctx == null) return true;
        Thread t = new Thread(new Runnable() { @Override public void run() { record(ctx); } }, "FpvBootLog");
        t.setDaemon(true);
        t.start();
        return true;
    }

    private static void record(final Context ctx) {
        try {
            File dir = new File(ctx.getExternalFilesDir(null), "logs");
            if (!dir.isDirectory()) dir.mkdirs();
            final File file = new File(dir, NAME);
            final FileOutputStream out = new FileOutputStream(file, false);
            String stamp = new SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.US).format(new Date());
            String ver = "?";
            try { ver = ctx.getPackageManager().getPackageInfo(ctx.getPackageName(), 0).versionName; } catch (Throwable ignored) { }
            out.write(("=== QuestFPV boot " + stamp + "  version " + ver + "  pid " + android.os.Process.myPid() +
                       "  Android " + Build.VERSION.RELEASE + " / " + Build.MODEL + " ===\n").getBytes("UTF-8"));
            out.flush();

            // mirror thread
            Thread mirror = new Thread(new Runnable() {
                @Override public void run() {
                    while (true) {
                        try { Thread.sleep(3000); } catch (InterruptedException e) { return; }
                        try { FpvLogExport.copy(ctx, file.getAbsolutePath(), "QuestFPV", NAME); } catch (Throwable ignored) { }
                    }
                }
            }, "FpvBootLogMirror");
            mirror.setDaemon(true);
            mirror.start();
            try { FpvLogExport.copy(ctx, file.getAbsolutePath(), "QuestFPV", NAME); } catch (Throwable ignored) { }

            Process p = Runtime.getRuntime().exec(new String[] {
                // all warnings/errors + Unity's own info lines (keeps the 3 MB cap for a long session)
                "logcat", "-v", "threadtime", "--pid=" + android.os.Process.myPid(), "*:W", "Unity:I", "OpenXR_SessionImpl:I" });
            BufferedReader r = new BufferedReader(new InputStreamReader(p.getInputStream(), "UTF-8"));
            long written = 0;
            String line;
            while ((line = r.readLine()) != null) {
                byte[] b = (line + "\n").getBytes("UTF-8");
                if (written + b.length > MAX_BYTES) break;   // cap: keep the start of the session
                out.write(b);
                written += b.length;
                out.flush();
            }
            out.close();
        } catch (Throwable ignored) { }
    }

    @Override public Cursor query(Uri u, String[] p, String s, String[] a, String o) { return null; }
    @Override public String getType(Uri u) { return null; }
    @Override public Uri insert(Uri u, ContentValues v) { return null; }
    @Override public int delete(Uri u, String s, String[] a) { return 0; }
    @Override public int update(Uri u, ContentValues v, String s, String[] a) { return 0; }
}
