package au.com.riviana.rivianaserver.api.txn.entities;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import lombok.Data;

@Data
@Entity
@Table(name = "ref_stats_curve", catalog = "game_ref") 
public class RefStatsCurve {
  @Id @Column private int level;
  @Column private int str;
  @Column private int agi;
  @Column(name="int_stat") private int intel;
  @Column private int vitality;
  @Column(name="ranged_power") private java.math.BigDecimal rangedPower;
  @Column(name="spell_power")  private java.math.BigDecimal spellPower;
  @Column(name="armor_pct")    private java.math.BigDecimal armorPct;
  @Column(name="resilience_pct") private java.math.BigDecimal resiliencePct;
  @Column(name="crit_damage_mult") private java.math.BigDecimal critDamageMult;
  @Column(name="base_hp_per_vit")  private java.math.BigDecimal baseHpPerVit;
  @Column(name="base_resource")    private int baseResource;
  @Column(name="base_crit_chance") private java.math.BigDecimal baseCritChance;
  @Column(name="base_attack_speed")private java.math.BigDecimal baseAttackSpeed;
}