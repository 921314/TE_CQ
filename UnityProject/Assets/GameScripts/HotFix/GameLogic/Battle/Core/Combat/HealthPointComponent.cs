namespace EGamePlay.Combat
{
    public sealed class HealthPointComponent : Component
    {
        public FloatNumeric HealthPointNumeric;
        public FloatNumeric HealthPointMaxNumeric;
        public int Value { get => (int)HealthPointNumeric.Value; }
        public int MaxValue { get => (int)HealthPointMaxNumeric.Value; }


        public void Reset()
        {
            if (IsDisposed || Entity is BattleActor actor && actor.Dead) return;
            HealthPointNumeric.SetBase(HealthPointMaxNumeric.Value);
        }

        public void SetMaxValue(int value)
        {
            HealthPointMaxNumeric.SetBase(value);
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
            return (int)(MaxValue * pct);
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
