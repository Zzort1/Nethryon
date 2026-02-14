package au.com.riviana.rivianaserver.service;

import java.nio.charset.StandardCharsets;
import java.util.UUID;

import org.springframework.core.env.Environment;
import org.springframework.stereotype.Component;

import io.jsonwebtoken.Claims;
import io.jsonwebtoken.Jws;
import io.jsonwebtoken.Jwts;
import io.jsonwebtoken.security.Keys;
import lombok.RequiredArgsConstructor;

@Component
@RequiredArgsConstructor
public class JwtService {
  private final Environment env;

  private static final long ALLOWED_SKEW_SECONDS = 120; // allow up to 120 seconds skew for exp/nbf validation

  
   public long getAccessTtlSeconds() {
    int ttlMinutes = Integer.parseInt(env.getProperty("app.jwt.ttl-minutes", "60"));
    return ttlMinutes * 60L;
  }

  public String generate(UUID accountId, String username) {
    String secret = env.getProperty("app.jwt.secret");
    long ttlSeconds = getAccessTtlSeconds();

    var now = java.time.Instant.now();
    var exp = now.plusSeconds(ttlSeconds);

    var builder = Jwts.builder()
        .subject(accountId.toString())
        .issuedAt(java.util.Date.from(now))
        .expiration(java.util.Date.from(exp));

    // Only include username claim if provided
    if (username != null && !username.isBlank()) {
      builder.claim("u", username);
    }

    return builder
        .signWith(Keys.hmacShaKeyFor(secret.getBytes(StandardCharsets.UTF_8)))
        .compact();
  }

  public Jws<Claims> parse(String token) {
    String secret = env.getProperty("app.jwt.secret");
    return Jwts.parser()
        .verifyWith(Keys.hmacShaKeyFor(secret.getBytes(StandardCharsets.UTF_8)))
        .clockSkewSeconds(ALLOWED_SKEW_SECONDS)
        .build()
        .parseSignedClaims(token);
  }

  /**
   * Static service token for dedicated/host server processes.
   * Config: app.server.token
   *
   * Clients should NEVER have this.
   */
  public boolean isServerToken(String token) {
    String serverToken = env.getProperty("app.server.token");
    if (serverToken == null || serverToken.isBlank() || token == null)
      return false;
    return constantTimeEquals(token, serverToken);
  }

  private static boolean constantTimeEquals(String a, String b) {
    // Constant-time compare to reduce timing leaks
    byte[] aa = a.getBytes(StandardCharsets.UTF_8);
    byte[] bb = b.getBytes(StandardCharsets.UTF_8);

    int diff = aa.length ^ bb.length;
    int len = Math.min(aa.length, bb.length);
    for (int i = 0; i < len; i++) {
      diff |= (aa[i] ^ bb[i]);
    }
    return diff == 0;
  }
}
