package au.com.riviana.rivianaserver.service;

/**
 * Thrown when a wallet spend operation cannot be completed due to insufficient funds.
 */
public class WalletInsufficientFundsException extends RuntimeException {
  public WalletInsufficientFundsException(String message) {
    super(message);
  }
}
