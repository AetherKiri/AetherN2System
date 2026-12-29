chapter main {
    #SYSTEM_text_speed = 0;
    $SYSTEM_text_interval = 0;
    $SYSTEM_text_waitkey = true;
    #SYSTEM_skip_absolute = false;
    CreateColor("bg", 1, 0, 0, 800, 600, RED);
    CreateWindow("dialogue", 10, 20, 20, 600, 280, false);
    if (!Conquest("nss/boot.nss", "main", null)) {
        Conquest("file:nss/boot.nss", "main", true);
        LoadText("main", "dialogue", "line", 600, 280, 0, 32);
        $SYSTEM_skip = true;
        Request("@line", Enter);
        WaitText("@line", 0);
        $SYSTEM_skip = false;
        CreateColor("read", 2, 0, 0, 800, 600, BLUE);
        WaitKey();
    } else {
        if (Conquest("boot", "main", false)) {
            CreateColor("cleared", 2, 0, 0, 800, 600, YELLOW);
        }
        LoadText("main", "dialogue", "line", 600, 280, 0, 32);
        $SYSTEM_skip = true;
        Request("@line", Enter);
        WaitText("@line", 0);
        CreateColor("continued", 3, 0, 0, 800, 600, WHITE);
        WaitKey();
    }
    WaitKey();
<PRE dialogue>
[line]
Read this line.
</PRE>
}
