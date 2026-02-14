package au.com.riviana.rivianaserver.api.web;

import java.util.Map;

import org.springframework.http.HttpStatus;
import org.springframework.orm.ObjectOptimisticLockingFailureException;
import org.springframework.web.bind.annotation.ExceptionHandler;
import org.springframework.web.bind.annotation.ResponseStatus;
import org.springframework.web.bind.annotation.RestControllerAdvice;

/**
 * Normalize common API error mappings.
 *
 * In particular: optimistic lock failures should not be treated as auth failures.
 */
@RestControllerAdvice
public class ApiExceptionHandler {

    @ExceptionHandler(ObjectOptimisticLockingFailureException.class)
    @ResponseStatus(HttpStatus.CONFLICT)
    public Map<String, Object> optimisticLock(ObjectOptimisticLockingFailureException ex) {
        return Map.of(
                "error", "optimistic_lock",
                "message", "Row was updated concurrently. Please retry.");
    }
}
