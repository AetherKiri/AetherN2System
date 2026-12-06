chapter main
{
    #SYSTEM_text_speed = 0;
    $SYSTEM_text_interval = 0;
    CreateColor("background", 0, 0, 0, 640, 360, "BLACK");
    CreateText("title", 10, 20, 10, 580, 90, "<FONT incolor=GREEN>Aether N2 text</FONT> <RUBY text=むらまさ>村正</RUBY><BR>Inline font, ruby and line break");
    if (ImageHorizon("title") > 20 && ImageHorizon("title") <= 580 && ImageVertical("title") > 20 && ImageVertical("title") <= 90) {
        CreateColor("dimensions-ok", 20, 620, 0, 20, 20, "GREEN");
    }
    CreateWindow("dialogue", 10, 20, 140, 580, 190, true);
    LoadText("main", "dialogue", "page", 580, 190, 0, 32);
    Request("@page", Enter);
    WaitText("@page", 0);
    CreateColor("complete", 20, 620, 340, 20, 20, "GREEN");
    WaitKey();
    Delete("dialogue");
    Delete("title");
    CreateChoice("choice");
    CreateColor("choice/panel", 40, 400, 40, 51, 241, WHITE);
    SetFont("@fixture", 20, RED, BLACK, Normal, null);
    CreateText("choice/panel/label", 41, inherit, inherit, auto, auto, "選択肢");
    Rotate("choice/panel/label", 0, @0, @0, 90, null, false);
    Move("choice/panel/label", 0, @-11, @0, null, false);
    CreateColor("choice/panel/marker", 42, inherit, inherit, 4, 3, BLUE);
    WaitKey();
    Exit();
<PRE dialogue>
[page]
First dialogue line <k>after the inline halt.

<FONT incolor=RED>Second dialogue page</FONT><k>
{CreateColor("inline-code", 30, 0, 340, 20, 20, "BLUE");}
Third line after inline code.
</PRE>
}
