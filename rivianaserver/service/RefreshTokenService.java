package au.com.riviana.rivianaserver.service;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.SecureRandom;
import java.time.OffsetDateTime;
import java.time.ZoneOffset;
import java.util.HexFormat;
import java.util.UUID;

import org.springframework.beans.factory.annotation.Value;
import org.springframework.http.HttpStatus;
import org.springframework.stereotype.Service;
import org.springframework.web.server.ResponseStatusException;

import au.com.riviana.rivianaserver.api.txn.entities.RefreshToken;
import au.com.riviana.rivianaserver.api.txn.repository.RefreshTokenRepository;
import lombok.RequiredArgsConstructor;

@Service
@RequiredArgsConstructor
public class RefreshTokenService {

  private final RefreshTokenRepository repo;

  // Example: 14 days. Tune as you like.
  @Value("${app.refresh.ttl-days:14}")
//   @Value("${app.refresh.ttl-minutes:5}")
  private int refreshTtlDays;

  private final SecureRandom rng = new SecureRandom();

  public String issue(UUID accountId) {
    String raw = newRawToken();
    String hash = sha256Hex(raw);

    var now = OffsetDateTime.now(ZoneOffset.UTC);

    var rt = new RefreshToken();
    rt.setAccountId(accountId);
    rt.setTokenHash(hash);
    rt.setCreatedUtc(now);
    rt.setExpiresUtc(now.plusDays(refreshTtlDays));

    repo.save(rt);
    return raw;
  }

  public UUID validateAndGetAccountId(String rawToken) {
    var rt = repo.findByTokenHash(sha256Hex(rawToken))
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Invalid refresh token"));

    if (rt.getRevokedUtc() != null)
      throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Refresh token revoked");

    if (rt.getExpiresUtc().isBefore(OffsetDateTime.now(ZoneOffset.UTC)))
      throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Refresh token expired");

    return rt.getAccountId();
  }

  public String rotate(String rawToken) {
    String oldHash = sha256Hex(rawToken);

    var rt = repo.findByTokenHash(oldHash)
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Invalid refresh token"));

    if (rt.getRevokedUtc() != null)
      throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Refresh token revoked");

    if (rt.getExpiresUtc().isBefore(OffsetDateTime.now(ZoneOffset.UTC)))
      throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Refresh token expired");

    // Create new token
    String newRaw = newRawToken();
    String newHash = sha256Hex(newRaw);

    // Revoke old, link to new
    rt.setRevokedUtc(OffsetDateTime.now(ZoneOffset.UTC));
    rt.setReplacedByTokenHash(newHash);
    repo.save(rt);

    // Persist new
    var now = OffsetDateTime.now(ZoneOffset.UTC);
    var next = new RefreshToken();
    next.setAccountId(rt.getAccountId());
    next.setTokenHash(newHash);
    next.setCreatedUtc(now);
    next.setExpiresUtc(now.plusDays(refreshTtlDays));
    repo.save(next);

    return newRaw;
  }

  private String newRawToken() {
    byte[] bytes = new byte[32];
    rng.nextBytes(bytes);
    return java.util.Base64.getUrlEncoder().withoutPadding().encodeToString(bytes);
  }

  private static String sha256Hex(String value) {
    try {
      MessageDigest md = MessageDigest.getInstance("SHA-256");
      byte[] dig = md.digest(value.getBytes(StandardCharsets.UTF_8));
      return HexFormat.of().formatHex(dig);
    } catch (Exception e) {
      throw new IllegalStateException("SHA-256 not available", e);
    }
  }
}
