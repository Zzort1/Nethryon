package au.com.riviana.rivianaserver.api.web.Controller.ControllerAdvice;

import java.util.Map;

import org.springframework.dao.DuplicateKeyException;
import org.springframework.http.ResponseEntity;
import org.springframework.web.bind.annotation.ControllerAdvice;
import org.springframework.web.bind.annotation.ExceptionHandler;

import au.com.riviana.rivianaserver.service.WalletInsufficientFundsException;

@ControllerAdvice
class ApiErrors {
  @ExceptionHandler(DuplicateKeyException.class)
  ResponseEntity<Map<String,String>> dup(DuplicateKeyException e) {
    return ResponseEntity.status(409).body(Map.of("error", e.getMessage()));
  }
  @ExceptionHandler(IllegalArgumentException.class)
  ResponseEntity<Map<String,String>> bad(IllegalArgumentException e) {
    return ResponseEntity.badRequest().body(Map.of("error", e.getMessage()));
  }

  @ExceptionHandler(WalletInsufficientFundsException.class)
  ResponseEntity<Map<String,String>> insufficient(WalletInsufficientFundsException e) {
    // 409 because the request is valid but conflicts with current wallet state
    return ResponseEntity.status(409).body(Map.of("error", e.getMessage()));
  }
}
