package au.com.riviana.rivianaserver.config;

import java.io.IOException;
import java.util.List;

import org.springframework.core.env.Environment;
import org.springframework.security.authentication.UsernamePasswordAuthenticationToken;
import org.springframework.security.core.authority.SimpleGrantedAuthority;
import org.springframework.security.core.context.SecurityContextHolder;
import org.springframework.web.filter.OncePerRequestFilter;

import au.com.riviana.rivianaserver.service.JwtService;
import jakarta.servlet.FilterChain;
import jakarta.servlet.ServletException;
import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletResponse;

public class JwtAuthFilter extends OncePerRequestFilter {

  private static final String BEARER_PREFIX = "Bearer ";
  private final JwtService jwt;
  private final Environment env;

  public JwtAuthFilter(JwtService jwt, Environment env) {
    this.jwt = jwt;
    this.env = env;
  }

  public static boolean isServiceToken(String token, Environment env) {
    String serverToken = env.getProperty("app.server.token");
    return serverToken != null && serverToken.equals(token);
  }

  @Override
  protected boolean shouldNotFilter(HttpServletRequest request) throws ServletException {
    String path = request.getServletPath();
    return path.startsWith("/auth/")
        || path.startsWith("/v3/api-docs")
        || path.startsWith("/swagger-ui")
        || path.startsWith("/swagger-resources")
        || path.startsWith("/webjars/")
        || path.startsWith("/actuator/health");
  }

  @Override
  protected void doFilterInternal(HttpServletRequest req,
      HttpServletResponse res,
      FilterChain chain)
      throws ServletException, IOException {

    if (SecurityContextHolder.getContext().getAuthentication() != null) {
      chain.doFilter(req, res);
      return;
    }

    String header = req.getHeader("Authorization");
    if (header == null || !header.startsWith(BEARER_PREFIX)) {
      chain.doFilter(req, res);
      return;
    }

    String token = header.substring(BEARER_PREFIX.length());

    try {
      if (isServiceToken(token, env) || jwt.isServerToken(token)) {
        var auth = new UsernamePasswordAuthenticationToken(
            "SERVICE", null,
            List.of(
                new SimpleGrantedAuthority("ROLE_SERVER"),
                new SimpleGrantedAuthority("ROLE_SERVICE")));
        SecurityContextHolder.getContext().setAuthentication(auth);
      } else {
        var j = jwt.parse(token);
        String accountId = j.getPayload().getSubject();

        var auth = new UsernamePasswordAuthenticationToken(accountId, null, List.of());
        SecurityContextHolder.getContext().setAuthentication(auth);
      }
    } catch (Exception e) {
      SecurityContextHolder.clearContext();
      res.setStatus(HttpServletResponse.SC_UNAUTHORIZED);
      res.setContentType("application/json");
      res.getWriter().write("{\"error\":\"unauthorized\",\"message\":\"Invalid or expired token\"}");
      return;
    }

    // IMPORTANT: outside try/catch
    chain.doFilter(req, res);
  }
}
