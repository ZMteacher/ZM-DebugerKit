package com.zm.debugkit;

import android.content.ContentProvider;
import android.content.ContentValues;
import android.content.Context;
import android.content.pm.PackageManager;
import android.content.pm.ProviderInfo;
import android.database.Cursor;
import android.database.MatrixCursor;
import android.net.Uri;
import android.os.ParcelFileDescriptor;
import android.provider.OpenableColumns;

import java.io.File;
import java.io.FileNotFoundException;
import java.io.IOException;
import java.util.List;
import java.util.Locale;

/**
 * Zero-AndroidX read-only log file ContentProvider for ZMDebugKit:
 * - Depends only on standard Android SDK (no androidx.core:core Maven dependency, zero startup ClassNotFoundException).
 * - Strictly read-only access restricted to .log / .txt / .json inside app sandbox directories, blocking path traversal.
 * - Implements OpenableColumns.DISPLAY_NAME and SIZE for DingTalk / WeChat / Android Share Sheet compatibility.
 */
public final class ZMDebugKitFileProvider extends ContentProvider {
    private static final String ROOT_EXTERNAL = "ext";
    private static final String ROOT_INTERNAL = "int";
    private static final String ROOT_CACHE = "cache";

    public static Uri getUriForFile(Context context, String authority, File file) {
        if (context == null || authority == null || authority.length() == 0 || file == null) {
            return null;
        }
        try {
            // 必须确认该 authority 在 AndroidManifest.xml 中确实注册到 ZMDebugKitFileProvider，
            // 避免未配置时破坏文本降级分享，也避免劫持宿主自配的 androidx.core.content.FileProvider
            PackageManager pm = context.getPackageManager();
            if (pm == null) {
                return null;
            }
            ProviderInfo providerInfo = pm.resolveContentProvider(authority, 0);
            if (providerInfo == null || !ZMDebugKitFileProvider.class.getName().equals(providerInfo.name)) {
                return null;
            }

            if (!file.exists() || !file.isFile() || !isAllowedLogFileName(file.getName())) {
                return null;
            }

            String canonicalPath = file.getCanonicalPath();
            String rootTag = null;
            String relative = null;

            File extDir = context.getExternalFilesDir(null);
            if (extDir != null) {
                relative = tryMakeRelative(extDir, canonicalPath);
                if (relative != null) {
                    rootTag = ROOT_EXTERNAL;
                }
            }
            if (rootTag == null) {
                File intDir = context.getFilesDir();
                if (intDir != null) {
                    relative = tryMakeRelative(intDir, canonicalPath);
                    if (relative != null) {
                        rootTag = ROOT_INTERNAL;
                    }
                }
            }
            if (rootTag == null) {
                File cacheDir = context.getCacheDir();
                if (cacheDir != null) {
                    relative = tryMakeRelative(cacheDir, canonicalPath);
                    if (relative != null) {
                        rootTag = ROOT_CACHE;
                    }
                }
            }
            if (rootTag == null || relative == null) {
                return null;
            }

            Uri.Builder builder = new Uri.Builder()
                    .scheme("content")
                    .authority(authority)
                    .appendPath(rootTag);
            String[] segments = relative.split("/");
            for (int i = 0; i < segments.length; i++) {
                if (segments[i].length() > 0) {
                    builder.appendPath(segments[i]);
                }
            }
            return builder.build();
        } catch (IOException ex) {
            return null;
        }
    }

    private static String tryMakeRelative(File rootDir, String canonicalFilePath) throws IOException {
        String rootPath = rootDir.getCanonicalPath();
        String prefix = rootPath.endsWith(File.separator) ? rootPath : (rootPath + File.separator);
        if (!canonicalFilePath.startsWith(prefix)) {
            return null;
        }
        return canonicalFilePath.substring(prefix.length()).replace(File.separatorChar, '/');
    }

    private File resolveSafeFile(Uri uri) throws FileNotFoundException {
        Context context = getContext();
        if (context == null || uri == null) {
            throw new FileNotFoundException("Invalid context or uri");
        }
        List<String> segments = uri.getPathSegments();
        if (segments == null || segments.size() < 2) {
            throw new FileNotFoundException("Invalid uri path");
        }

        String rootTag = segments.get(0);
        File rootDir;
        if (ROOT_EXTERNAL.equals(rootTag)) {
            rootDir = context.getExternalFilesDir(null);
        } else if (ROOT_INTERNAL.equals(rootTag)) {
            rootDir = context.getFilesDir();
        } else if (ROOT_CACHE.equals(rootTag)) {
            rootDir = context.getCacheDir();
        } else {
            throw new FileNotFoundException("Unknown root tag");
        }
        if (rootDir == null) {
            throw new FileNotFoundException("Root directory unavailable");
        }

        File current = rootDir;
        for (int i = 1; i < segments.size(); i++) {
            String seg = segments.get(i);
            if (seg == null || seg.length() == 0 || ".".equals(seg) || "..".equals(seg)
                    || seg.indexOf('/') >= 0 || seg.indexOf('\\') >= 0) {
                throw new FileNotFoundException("Unsafe path segment");
            }
            current = new File(current, seg);
        }

        try {
            String rootCanonical = rootDir.getCanonicalPath();
            String fileCanonical = current.getCanonicalPath();
            String prefix = rootCanonical.endsWith(File.separator) ? rootCanonical : (rootCanonical + File.separator);
            if (!fileCanonical.startsWith(prefix)) {
                throw new FileNotFoundException("Path traversal blocked");
            }
        } catch (IOException ex) {
            throw new FileNotFoundException("Canonical path failed");
        }

        if (!isAllowedLogFileName(current.getName())) {
            throw new FileNotFoundException("Unsupported file extension");
        }
        if (!current.exists() || !current.isFile()) {
            throw new FileNotFoundException("File does not exist");
        }
        return current;
    }

    private static boolean isAllowedLogFileName(String name) {
        if (name == null || name.length() == 0) {
            return false;
        }
        String lower = name.toLowerCase(Locale.ROOT);
        return lower.endsWith(".log") || lower.endsWith(".txt") || lower.endsWith(".json");
    }

    @Override
    public boolean onCreate() {
        return true;
    }

    @Override
    public Cursor query(Uri uri, String[] projection, String selection, String[] selectionArgs, String sortOrder) {
        File file;
        try {
            file = resolveSafeFile(uri);
        } catch (FileNotFoundException ex) {
            return null;
        }

        String[] cols = (projection != null && projection.length > 0)
                ? projection
                : new String[]{OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE};

        String[] validCols = new String[cols.length];
        Object[] values = new Object[cols.length];
        int count = 0;
        for (int i = 0; i < cols.length; i++) {
            String col = cols[i];
            if (OpenableColumns.DISPLAY_NAME.equals(col)) {
                validCols[count] = OpenableColumns.DISPLAY_NAME;
                values[count] = file.getName();
                count++;
            } else if (OpenableColumns.SIZE.equals(col)) {
                validCols[count] = OpenableColumns.SIZE;
                values[count] = Long.valueOf(file.length());
                count++;
            }
        }

        String[] finalCols = new String[count];
        Object[] finalValues = new Object[count];
        System.arraycopy(validCols, 0, finalCols, 0, count);
        System.arraycopy(values, 0, finalValues, 0, count);

        MatrixCursor cursor = new MatrixCursor(finalCols, 1);
        cursor.addRow(finalValues);
        return cursor;
    }

    @Override
    public String getType(Uri uri) {
        if (uri != null && uri.getLastPathSegment() != null
                && uri.getLastPathSegment().toLowerCase(Locale.ROOT).endsWith(".json")) {
            return "application/json";
        }
        return "text/plain";
    }

    @Override
    public ParcelFileDescriptor openFile(Uri uri, String mode) throws FileNotFoundException {
        if (mode == null || !"r".equals(mode)) {
            throw new SecurityException("Read-only provider");
        }
        File file = resolveSafeFile(uri);
        return ParcelFileDescriptor.open(file, ParcelFileDescriptor.MODE_READ_ONLY);
    }

    @Override
    public Uri insert(Uri uri, ContentValues values) {
        throw new UnsupportedOperationException("Read-only provider");
    }

    @Override
    public int delete(Uri uri, String selection, String[] selectionArgs) {
        throw new UnsupportedOperationException("Read-only provider");
    }

    @Override
    public int update(Uri uri, ContentValues values, String selection, String[] selectionArgs) {
        throw new UnsupportedOperationException("Read-only provider");
    }
}
