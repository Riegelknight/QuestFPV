package com.fpvsim;

import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Context;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.provider.MediaStore;

import java.io.File;
import java.io.FileInputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.concurrent.atomic.AtomicBoolean;

/**
 * Copies the QuestFPV debug log into the shared Download folder WITHOUT any storage
 * permission: on Android 10+ an app may create and rewrite its OWN entries in
 * MediaStore.Downloads freely. The file shows up as Download/QuestFPV/questfpv_log.txt in the
 * Quest Files app, in any file manager and over USB (MTP) - no ADB, no developer mode.
 *
 * Exactly one copy runs at a time (single worker, busy flag), so two exports can never
 * write the same file with independent positions (the QuestSaber v1.7 lesson).
 * Every method returns a short status string and never throws.
 */
public final class FpvLogExport {
    private static final AtomicBoolean busy = new AtomicBoolean(false);
    private static volatile String lastStatus = "noch nicht exportiert";
    private static final java.util.concurrent.ConcurrentHashMap<String, Uri> uris = new java.util.concurrent.ConcurrentHashMap<String, Uri>();

    private FpvLogExport() { }

    /** Creates (if needed) and returns Android/media/<pkg>; "" when unavailable. */
    public static String ensureMediaDir(Context ctx) {
        try {
            File[] dirs = ctx.getExternalMediaDirs();
            if (dirs != null) {
                for (File d : dirs) {
                    if (d == null) continue;
                    if (!d.isDirectory()) d.mkdirs();
                    if (d.isDirectory()) return d.getAbsolutePath();
                }
            }
        } catch (Throwable ignored) { }
        return "";
    }

    public static String lastStatus() { return lastStatus; }

    private static volatile Thread autoThread = null;

    /**
     * Keeps exporting the log from a Java thread, independent of Unity's main loop. If the game
     * hangs before its first frame (black screen / loading dots), the copy in Download still
     * gets refreshed, so the log shows where it stopped.
     */
    public static synchronized String startAutoExport(final Context ctx, final String srcPath, final String subFolder,
                                                      final String displayName, final long periodMs) {
        if (autoThread != null) return "running";
        final Context app = ctx.getApplicationContext() != null ? ctx.getApplicationContext() : ctx;
        autoThread = new Thread(new Runnable() {
            @Override public void run() {
                while (true) {
                    try { Thread.sleep(periodMs); } catch (InterruptedException e) { return; }
                    if (busy.compareAndSet(false, true)) {
                        try { lastStatus = copy(app, srcPath, subFolder, displayName); }
                        catch (Throwable t) { lastStatus = "Fehler: " + t; }
                        finally { busy.set(false); }
                    }
                }
            }
        }, "FpvLogAutoExport");
        autoThread.setDaemon(true);
        autoThread.start();
        return "started";
    }

    /** Asynchronous export (worker thread). Skipped while a previous export still runs. */
    public static String exportAsync(final Context ctx, final String srcPath, final String subFolder, final String displayName) {
        if (!busy.compareAndSet(false, true)) return "busy";
        Thread t = new Thread(new Runnable() {
            @Override public void run() {
                try { lastStatus = copy(ctx, srcPath, subFolder, displayName); }
                catch (Throwable e) { lastStatus = "Fehler: " + e; }
                finally { busy.set(false); }
            }
        }, "FpvLogExport");
        t.setDaemon(true);
        t.start();
        return "queued";
    }

    /** Synchronous export, used on quit (a worker thread could be killed with the process). */
    public static String exportNow(Context ctx, String srcPath, String subFolder, String displayName) {
        if (!busy.compareAndSet(false, true)) return "busy";
        try { lastStatus = copy(ctx, srcPath, subFolder, displayName); }
        catch (Throwable e) { lastStatus = "Fehler: " + e; }
        finally { busy.set(false); }
        return lastStatus;
    }

    private static long copiedLength = -1, copiedModified = -1;   // what the last copy contained

    static String copy(Context ctx, String srcPath, String subFolder, String displayName) throws Exception {
        if (Build.VERSION.SDK_INT < 29) return "Android < 10: kein MediaStore-Export";
        File src = new File(srcPath);
        if (!src.isFile()) return "Quelle fehlt";
        long len = src.length(), mod = src.lastModified();
        if (len == copiedLength && mod == copiedModified) return "ok (unverändert)";   // nothing new: no copy every 3 s

        ContentResolver cr = ctx.getContentResolver();
        Uri collection = MediaStore.Downloads.EXTERNAL_CONTENT_URI;
        String rel = Environment.DIRECTORY_DOWNLOADS + "/" + subFolder + "/";

        Uri item = uris.get(displayName);
        if (item == null) {
            // First export of this process: remove every copy this app made before ("name.txt",
            // "name (1).txt", ...). Without a storage permission the query only sees our own entries,
            // so nothing of anybody else can be touched.
            String stem = displayName.endsWith(".txt") ? displayName.substring(0, displayName.length() - 4) : displayName;
            Cursor c = null;
            try {
                c = cr.query(collection, new String[] { MediaStore.MediaColumns._ID },
                        MediaStore.MediaColumns.RELATIVE_PATH + "=? AND (" + MediaStore.MediaColumns.DISPLAY_NAME + "=? OR " +
                        MediaStore.MediaColumns.DISPLAY_NAME + " LIKE ?)",
                        new String[] { rel, displayName, stem + " (%" }, null);
                while (c != null && c.moveToNext()) {
                    try { cr.delete(Uri.withAppendedPath(collection, String.valueOf(c.getLong(0))), null, null); }
                    catch (Throwable ignored) { }
                }
            } finally {
                if (c != null) c.close();
            }
        }
        if (item == null) {
            ContentValues v = new ContentValues();
            v.put(MediaStore.MediaColumns.DISPLAY_NAME, displayName);
            v.put(MediaStore.MediaColumns.MIME_TYPE, "text/plain");
            v.put(MediaStore.MediaColumns.RELATIVE_PATH, rel);
            item = cr.insert(collection, v);
            if (item == null) return "insert fehlgeschlagen";
        }

        InputStream in = null;
        OutputStream os = null;
        long total = 0;
        try {
            in = new FileInputStream(src);
            os = cr.openOutputStream(item, "wt");   // "wt" = write + truncate
            if (os == null) { uris.remove(displayName); return "openOutputStream null"; }
            byte[] buf = new byte[64 * 1024];
            int n;
            while ((n = in.read(buf)) > 0) { os.write(buf, 0, n); total += n; }
            os.flush();
        } catch (SecurityException se) {
            uris.remove(displayName);   // entry belongs to an older install: create a fresh one next time
            throw se;
        } finally {
            try { if (os != null) os.close(); } catch (Throwable ignored) { }
            try { if (in != null) in.close(); } catch (Throwable ignored) { }
        }
        uris.put(displayName, item);
        copiedLength = len; copiedModified = mod;
        return "ok " + total + " B -> Download/" + subFolder + "/" + displayName;
    }
}
