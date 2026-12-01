namespace AMP.Datatypes {
    public enum ItemHolderType : byte {
        NONE        = (byte) 0,
        ITEM,
        PLAYER,
        CREATURE,
        WORLD       // Holder in the level (weapon rack, statue), see WorldHolders
    }
}
