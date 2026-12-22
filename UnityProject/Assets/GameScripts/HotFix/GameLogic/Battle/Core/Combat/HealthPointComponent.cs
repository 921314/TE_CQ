namespace EGamePlay.Combat
{
    public sealed class HealthPointComponent : Component
    {
        public FloatNumeric HealthPointNumeric;
        public FloatNumeric HealthPointMaxNumeric;
        public int Value => HealthPointNumeric.IntegerValue;
        public int MaxValue => HealthPointMaxNumeric.IntegerValue;


        public void Reset()
        {
            if (IsDisposed || Entity is BattleActor actor && actor.Dead) return;
            HealthPointNumeric.SetBase(MaxValue);
        }

        public void SetMaxValue(int value)
        {
            if (IsDisposed) return;
            if (value < 1) throw new System.ArgumentOutOfRangeException(nameof(value));
            HealthPointMaxNumeric.SetBase(value);
            if (Value > MaxValue) HealthPointNumeric.SetBase(MaxValue);
        }

        public void Minus(int value)
        {
            if (IsDisposed || value <= 0) return;
            HealthPointNumeric.MinusBase(value);
            if (CheckDead() && Entity is BattleActor actor) actor.Battle?.Retire(actor);
        }

        // The damage pipeline defers death until post-hit passives have finished.
        public void DeductForHit(int value)
        {
            if (!IsDisposed && value > 0) HealthPointNumeric.MinusBase(value);
        }

        public void Add(int value)
        {
            if (IsDisposed || value <= 0 || Entity is BattleActor actor && actor.Dead) return;
            if ((long)value + Value > MaxValue)
            {
                HealthPointNumeric.SetBase(MaxValue);
                return;
            }
            HealthPointNumeric.AddBase(value);
        }

        public void SetDie()
        {
            Minus(Value);
        }

        public float ToPercent()
        {
            return MaxValue > 0 ? (float)Value / MaxValue : 0;
        }

        public int GetPercentHealth(float pct)
        {
            return (int)System.Math.Clamp((double)MaxValue * pct, 0d, int.MaxValue);
        }

        public bool IsFull()
        {
            return Value == MaxValue;
        }

        public bool CheckDead()
        {
            return Value <= 0;
        }
    }
}
