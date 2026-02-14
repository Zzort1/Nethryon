package au.com.riviana.rivianaserver.api.txn.repository;

import org.springframework.data.jpa.repository.JpaRepository;
import au.com.riviana.rivianaserver.api.txn.entities.RefStatsCurve;

public interface RefStatsCurveRepository extends JpaRepository<RefStatsCurve, Integer> {
}