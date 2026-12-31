package com.vibeskua.controller;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.Build;
import android.security.KeyPairGeneratorSpec;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.Base64;

import java.math.BigInteger;
import java.nio.charset.StandardCharsets;
import java.security.KeyPairGenerator;
import java.security.KeyStore;
import java.security.PrivateKey;
import java.security.PublicKey;
import java.security.cert.Certificate;
import java.util.Calendar;

import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;
import javax.security.auth.x500.X500Principal;

/** Encrypts the remote-control bearer token with a key held by Android Keystore. */
final class SecureTokenStore {
    private static final String PREFIX = "keystore-v1:";
    private static final String AES_ALIAS = "vibeskua.remote-token.aes";
    private static final String RSA_ALIAS = "vibeskua.remote-token.rsa";
    private static final String ANDROID_KEYSTORE = "AndroidKeyStore";

    private SecureTokenStore() { }

    static String readAndMigrate(Context context, SharedPreferences preferences, String key) throws Exception {
        String stored = preferences.getString(key, "");
        if (stored == null || stored.isEmpty())
            return "";

        if (stored.startsWith(PREFIX))
            return decrypt(stored);

        // Older releases kept this value in private preferences. Migrate it on read.
        preferences.edit().putString(key, encrypt(context, stored)).apply();
        return stored;
    }

    static String encrypt(Context context, String plaintext) throws Exception {
        if (plaintext == null || plaintext.isEmpty())
            return "";

        byte[] input = plaintext.getBytes(StandardCharsets.UTF_8);
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M) {
            SecretKey key = getOrCreateAesKey();
            Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
            cipher.init(Cipher.ENCRYPT_MODE, key);
            byte[] iv = cipher.getIV();
            byte[] ciphertext = cipher.doFinal(input);
            byte[] packed = new byte[1 + iv.length + ciphertext.length];
            packed[0] = (byte) iv.length;
            System.arraycopy(iv, 0, packed, 1, iv.length);
            System.arraycopy(ciphertext, 0, packed, 1 + iv.length, ciphertext.length);
            return PREFIX + "aes:" + Base64.encodeToString(packed, Base64.NO_WRAP);
        }

        // Android 5.x has Android Keystore RSA but not Keystore-backed AES keys.
        if (input.length > 245)
            throw new IllegalArgumentException("Token is too long to protect on this Android version.");
        PublicKey key = getOrCreateRsaPublicKey(context);
        Cipher cipher = Cipher.getInstance("RSA/ECB/PKCS1Padding");
        cipher.init(Cipher.ENCRYPT_MODE, key);
        return PREFIX + "rsa:" + Base64.encodeToString(cipher.doFinal(input), Base64.NO_WRAP);
    }

    private static String decrypt(String stored) throws Exception {
        String encrypted = stored.substring(PREFIX.length());
        if (encrypted.startsWith("aes:")) {
            byte[] packed = Base64.decode(encrypted.substring(4), Base64.NO_WRAP);
            if (packed.length < 2)
                throw new IllegalArgumentException("Stored token is malformed.");
            int ivLength = packed[0] & 0xff;
            if (ivLength == 0 || packed.length <= 1 + ivLength)
                throw new IllegalArgumentException("Stored token is malformed.");

            byte[] iv = new byte[ivLength];
            byte[] ciphertext = new byte[packed.length - 1 - ivLength];
            System.arraycopy(packed, 1, iv, 0, ivLength);
            System.arraycopy(packed, 1 + ivLength, ciphertext, 0, ciphertext.length);

            KeyStore keyStore = loadKeyStore();
            SecretKey key = (SecretKey) keyStore.getKey(AES_ALIAS, null);
            if (key == null)
                throw new IllegalStateException("Android Keystore token key is missing.");
            Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
            cipher.init(Cipher.DECRYPT_MODE, key, new GCMParameterSpec(128, iv));
            return new String(cipher.doFinal(ciphertext), StandardCharsets.UTF_8);
        }

        if (encrypted.startsWith("rsa:")) {
            byte[] ciphertext = Base64.decode(encrypted.substring(4), Base64.NO_WRAP);
            KeyStore keyStore = loadKeyStore();
            PrivateKey key = (PrivateKey) keyStore.getKey(RSA_ALIAS, null);
            if (key == null)
                throw new IllegalStateException("Android Keystore token key is missing.");
            Cipher cipher = Cipher.getInstance("RSA/ECB/PKCS1Padding");
            cipher.init(Cipher.DECRYPT_MODE, key);
            return new String(cipher.doFinal(ciphertext), StandardCharsets.UTF_8);
        }

        throw new IllegalArgumentException("Stored token format is unknown.");
    }

    private static SecretKey getOrCreateAesKey() throws Exception {
        KeyStore keyStore = loadKeyStore();
        if (keyStore.containsAlias(AES_ALIAS))
            return (SecretKey) keyStore.getKey(AES_ALIAS, null);

        KeyGenerator generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, ANDROID_KEYSTORE);
        generator.init(new KeyGenParameterSpec.Builder(AES_ALIAS,
                KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setRandomizedEncryptionRequired(true)
                .build());
        return generator.generateKey();
    }

    private static PublicKey getOrCreateRsaPublicKey(Context context) throws Exception {
        KeyStore keyStore = loadKeyStore();
        if (keyStore.containsAlias(RSA_ALIAS)) {
            Certificate certificate = keyStore.getCertificate(RSA_ALIAS);
            if (certificate == null)
                throw new IllegalStateException("Android Keystore token certificate is missing.");
            return certificate.getPublicKey();
        }

        Calendar start = Calendar.getInstance();
        Calendar end = Calendar.getInstance();
        end.add(Calendar.YEAR, 25);
        KeyPairGenerator generator = KeyPairGenerator.getInstance("RSA", ANDROID_KEYSTORE);
        generator.initialize(new KeyPairGeneratorSpec.Builder(context)
                .setAlias(RSA_ALIAS)
                .setSubject(new X500Principal("CN=VibeSkua Remote Token"))
                .setSerialNumber(BigInteger.ONE)
                .setStartDate(start.getTime())
                .setEndDate(end.getTime())
                .build());
        return generator.generateKeyPair().getPublic();
    }

    private static KeyStore loadKeyStore() throws Exception {
        KeyStore keyStore = KeyStore.getInstance(ANDROID_KEYSTORE);
        keyStore.load(null);
        return keyStore;
    }
}
