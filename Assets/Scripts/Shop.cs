using System;
using System.Collections.Generic;
using UnityEngine;
#if CAROUSEL_PORTABLE
using R = Raylib_cs;
#endif

namespace Carousel
{
    public sealed partial class Club
    {
        bool shop;
        int chosen, seenLoaves;
        float bombTime, healUntil, creditStarted;
        int creditAmount;
        const float CreditDuration = 1.25f, HealDuration = 1.5f;
        string victimName = "";
        static readonly (string id,string title,int cost,string description)[] Goods = {
            ("add","Добавить патрон",700,"Занимает случайное свободное место в барабане."),
            ("remove","Убрать патрон",500,"Удаляет случайный патрон. Хотя бы один должен остаться."),
            ("night","ПНВ",2000,"Зелёный фильтр позволяет видеть после поломки люстры."),
            ("helmet","Каска",2000,"Выдерживает одно попадание, в том числе по себе."),
            ("reverse","Карта разворота",1000,"Меняет направление передачи хода."),
            ("vodka","Водка",1000,"У случайного соперника до конца раунда качается прицел."),
            ("coolant","Незамерзайка",1500,"Ослепляет случайного соперника до конца раунда."),
            ("milk","Ведро молока",1500,"Снимает слепоту и тошноту."),
            ("book","Тетрадь смерти",4750,"Введите ник живого соперника."),
            ("bomb","Бомба",1700,"Через 40 секунд погибнут все. Попадание ускоряет взрыв."),
            ("all","All in",2000,"Шесть патронов сохраняют позиции до расходования."),
            ("chaos","Ещё больше БЕЗУМИЯ",2500,"Шанс события для всех: 10% → 50% со следующего раунда до закрытия комнаты."),
            ("snow","Снежок",900,"До конца раунда случайный соперник теряет возможность наклоняться."),
            ("medkit","Аптечка",1000,"Лечит ранение туловища. Снова можно пережить одно попадание в корпус."),
            ("loaf","Золотой батон",5000,"Немедленная победа и батон в личную коллекцию.")
        };
        static string EventName(string id)
        {
            switch(id)
            {
                case "freeze": return "Заморозка · наклоны отключены";
                case "blind": return "Слепота";
                case "sick": return "Тошнота";
                case "bomb": return "Бомба на столе";
                case "zero": return "Нулевой баланс";
                case "grant": return "Каждому +4500 $";
                case "all": return "Полный барабан";
                case "self": return "Кавказская рулетка · только в себя";
                default: return "";
            }
        }

#if CAROUSEL_PORTABLE
        readonly Dictionary<string,R.Texture2D> icons = new Dictionary<string,R.Texture2D>();
        void DrawShopImage(string id,float x,float y,float w,float h,Color tint)
        {
            if (!icons.TryGetValue(id,out var icon))
                icons[id] = icon = R.Raylib.LoadTexture(System.IO.Path.Combine(AppContext.BaseDirectory,"Resources","Shop",id+".png"));
            float scale = GUI.matrix.s;
            R.Raylib.DrawTexturePro(icon,new R.Rectangle(0,0,icon.Width,icon.Height),
                new R.Rectangle(x*scale,y*scale,w*scale,h*scale),System.Numerics.Vector2.Zero,0,new R.Color(tint.r,tint.g,tint.b,tint.a));
        }
        void ReleaseShopIcons() { foreach(var icon in icons.Values) R.Raylib.UnloadTexture(icon); }
#else
        readonly Dictionary<string,Texture2D> icons = new Dictionary<string,Texture2D>();
        void DrawShopImage(string id,float x,float y,float w,float h,Color tint)
        {
            if (!icons.TryGetValue(id,out var icon)) icons[id] = icon = Resources.Load<Texture2D>("Shop/"+id);
            var previous = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(new Rect(x,y,w,h),icon);
            GUI.color = previous;
        }
        void ReleaseShopIcons() { icons.Clear(); }
#endif
        void ItemIcon(string id,float x,float y,float size) => DrawShopImage(id,x,y,size,size,Color.white);

        void TrackWallet(Seat previous, Seat current, string phase)
        {
            float now = Time.realtimeSinceStartup;
            if (phase == "lobby") { creditAmount = 0; healUntil = 0; return; }
            int earned = current.earned - (previous?.earned ?? 0);
            if (earned > 0)
            {
                if (now - creditStarted >= CreditDuration) creditAmount = 0;
                creditAmount += earned;
                creditStarted = now;
            }
            if (phase == "match" && previous != null && previous.wounded && !current.wounded && current.alive)
                healUntil = now + HealDuration;
        }

        void HealthVignette(Seat seat)
        {
            float now = Time.realtimeSinceStartup;
            if (seat.wounded)
            {
                float alpha = mild ? .38f : .57f + .22f * Mathf.Sin(now * 4.8f);
                DrawShopImage("vignette",0,0,width,height,new Color(.92f,.045f,.07f,alpha));
            }
            else if (now < healUntil)
            {
                float fade = (healUntil - now) / HealDuration;
                DrawShopImage("vignette",0,0,width,height,new Color(.13f,.95f,.37f,fade));
            }
        }

        void WalletHUD(bool playing)
        {
            var seat = table.Find(me);
            float y = playing ? height-67 : height-255;
            float progress = Math.Min(1,(Time.realtimeSinceStartup-creditStarted)/CreditDuration);
            bool incoming = progress < 1 && creditAmount > 0;
            Fill(22,y,playing ? 204 : 145,47,Dark);
            int cash = incoming ? Math.Max(0,seat.cash-creditAmount) : seat.cash;
            Label(36,y+2,115,42,"$"+cash,26,Gold,true);
            if (incoming)
                Label(36,y-38+28*progress*progress,125,29,"+$"+creditAmount,21,0x78EF95,true);
            if (!playing) return;
            Label(146,y+2,85,42,PlayControls.Name(keys[5])+" · магазин",14,Paper);
            string status=(seat.helmet ? "Каска   " : "")+(seat.night ? "ПНВ   " : "")+
                (seat.blind ? "Слепота   " : "")+(seat.sick ? "Тошнота   " : "")+(seat.frozen ? "Заморозка" : "");
            Label(30,y-(incoming ? 72 : 38),500,32,status,17,Paper,true);
        }

        void RoundHUD()
        {
            string title = EventName(table.global);
            if (table.boosted) title += "   Шанс событий 50%";
            if (table.reverse) title += "   ‹ Обратный ход";
            if (table.bombEnd>0) title += "   Таймер  "+Math.Max(0,(int)Math.Ceiling(bombTime-Time.realtimeSinceStartup))+" с";
            if (title.Length>0)
            {
                Fill((width-490)/2,20,490,40,Dark);
                Label((width-490)/2,20,490,40,title.Trim(),19,Gold,true,TextAnchor.MiddleCenter);
            }
        }
        void ShopUI()
        {
            float x=(width-760)/2,y=(height-664)/2;
            Panel(x,y,760,664);
            Fill(x+2,y+2,756,55,Sea);
            Label(x+22,y+5,330,45,"Магазин",28,Paper,true);
            Label(x+460,y+5,274,45,"$"+table.Find(me).cash,25,Paper,true,TextAnchor.MiddleRight);
            Fill(x+20,y+120,720,1,0xC4BCA5);
            for(int i=0;i<Goods.Length;i++)
            {
                var item=Goods[i];
                bool loaf=item.id=="loaf";
                float left=x+20+(loaf?0:(i%2)*364);
                float top=y+(i<2?68:loaf?411:133+((i-2)/2)*45);
                float w=loaf?720:356, h=loaf?68:39;
                int tint=loaf?(chosen==i?0x966823:0x79542A):(chosen==i?Sea:Dark);
                if(Button(left,top,w,h,"",tint)) chosen=i;
                ItemIcon(item.id,left+6,top,loaf?68:39);
                Label(left+(loaf?88:52),top,w-150,h,item.title,loaf?25:17,loaf?0xFFDB84:Paper,true);
                Label(left+w-100,top,87,h,item.id=="chaos" && table.boosted ? "Активно" : "$"+item.cost,loaf?21:16,Gold,true,TextAnchor.MiddleRight);
            }
            var pick=Goods[chosen];
            Label(x+22,y+485,710,35,pick.description,18);
            if(pick.id=="book") victimName=Input(x+22,y+524,350,victimName,16);
            Label(x+22,y+565,715,30,notice,16,Vermilion);
            if(Button(x+20,y+603,200,43,"Закрыть",Muted)) shop=false;
            if(Button(x+454,y+603,285,43,"Купить за $"+pick.cost,Sea,!pending && table.Find(me).cash>=pick.cost && !(pick.id=="chaos" && table.boosted) && (pick.id!="medkit" || table.Find(me).wounded)))
            {
                pending=true;
                link.Send(new Command {type="buy", mode=pick.id, name=victimName, revision=table.revision});
            }
        }
    }
}
