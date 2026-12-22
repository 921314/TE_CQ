using System.Collections.Generic;

namespace EGamePlay.Combat
{
    /// <summary>
    /// 浮点型修饰器
    /// </summary>
    public class FloatModifier
    {
        public float Value;
    }

    /// <summary>
    /// 浮点型修饰器集合
    /// </summary>
    public class FloatModifierCollection
    {
        public float TotalValue { get; private set; }
        private List<FloatModifier> Modifiers { get; } = new List<FloatModifier>();

        public float AddModifier(FloatModifier modifier)
        {
            Modifiers.Add(modifier);
            Update();
            return TotalValue;
        }

        public float RemoveModifier(FloatModifier modifier)
        {
            Modifiers.Remove(modifier);
            Update();
            return TotalValue;
        }

        public void Update()
        {
            TotalValue = 0;
            foreach (var item in Modifiers)
            {
                TotalValue += item.Value;
            }
        }
    }

    public enum ModifierType : int
    {
        Add,
        PctAdd,
        FinalAdd,
        FinalPctAdd,
    }

    /// <summary>
    /// 浮点型数值
    /// </summary>
    public class FloatNumeric : Entity
    {
        // Health retains integer units even beyond the precision of a float.
        // Value/baseValue remain the legacy read-only projections for attribute UI.
        private bool IsHealth => AttributeType == AttributeType.HealthPoint ||
                                 AttributeType == AttributeType.HealthPointMax;
        private int healthBase;
        private float scalarBase, scalarValue;
        public int IntegerValue { get; private set; }
        public float Value => IsHealth ? IntegerValue : scalarValue;
        public float baseValue => IsHealth ? healthBase : scalarBase;
        public float add { get; private set; }
        public float pctAdd { get; private set; }
        public float finalAdd { get; private set; }
        public float finalPctAdd { get; private set; }
        private FloatModifierCollection[] modifiers;
        public AttributeType AttributeType { get; set; }


        public override void Awake()
        {
            healthBase = IntegerValue = 0;
            scalarBase = scalarValue = add = pctAdd = finalAdd = finalPctAdd = 0f;
        }

        private static int HealthUnits(double value) => (int)System.Math.Clamp(value, 0d, int.MaxValue);

        private float WriteBase(double value)
        {
            if (IsHealth) healthBase = HealthUnits(value);
            else scalarBase = (float)value;
            Update();
            return baseValue;
        }

        public float SetBase(int value) => WriteBase(value);
        public float SetBase(float value) => WriteBase(value);
        public float AddBase(int value) => WriteBase(IsHealth ? (double)healthBase + value : scalarBase + value);
        public float AddBase(float value) => WriteBase(IsHealth ? (double)healthBase + value : scalarBase + value);

        public float MinusBase(int value) =>
            WriteBase(System.Math.Max(0, IsHealth ? (double)healthBase - value : scalarBase - value));
        public float MinusBase(float value) =>
            WriteBase(System.Math.Max(0, IsHealth ? (double)healthBase - value : scalarBase - value));

        public void AddModifier(ModifierType modifierType, FloatModifier modifier)
        {
            modifiers ??= new FloatModifierCollection[4];
            var group = modifiers[(int)modifierType] ??= new FloatModifierCollection();
            ApplyTotal(modifierType, group.AddModifier(modifier));
        }

        internal void SetModifierValue(ModifierType modifierType, FloatModifier modifier, float value)
        {
            if (modifier.Value == value) return;
            modifier.Value = value;
            var group = modifiers[(int)modifierType];
            group.Update();
            ApplyTotal(modifierType, group.TotalValue);
        }

        public void RemoveModifier(ModifierType modifierType, FloatModifier modifier)
        {
            var group = modifiers?[(int)modifierType];
            if (group == null) return;
            ApplyTotal(modifierType, group.RemoveModifier(modifier));
        }

        private void ApplyTotal(ModifierType modifierType, float value)
        {
            if (modifierType == ModifierType.Add) add = value;
            if (modifierType == ModifierType.PctAdd) pctAdd = value;
            if (modifierType == ModifierType.FinalAdd) finalAdd = value;
            if (modifierType == ModifierType.FinalPctAdd) finalPctAdd = value;
            Update();
        }

        public new void Update()
        {
            if (IsHealth)
            {
                double adjusted = (healthBase + (double)add) * (100d + pctAdd) / 100d;
                IntegerValue = HealthUnits((adjusted + finalAdd) * (100d + finalPctAdd) / 100d);
            }
            else
            {
                float adjusted = (scalarBase + add) * (100 + pctAdd) / 100f;
                scalarValue = (adjusted + finalAdd) * (100 + finalPctAdd) / 100f;
            }
            Parent.GetComponent<AttributeComponent>().OnNumericUpdate(this);
        }
    }
}
