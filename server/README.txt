CLOUDWALL SERVER FOR LINUX

It needs 64 bit Linux on an Intel or AMD processor, OpenSSL (nearly always there already) and 2 GB of free memory.


TO TRY IT

  tar xzf cloudwall-server-linux.tar.gz
  cd cloudwall-server
  ./start.sh             the first time this only makes server.cfg
  nano server.cfg        set a password
  ./start.sh             Ctrl+C saves the world and stops it


TO KEEP IT RUNNING

  sudo ./install.sh
  sudo nano /opt/cloudwall/server.cfg
  sudo systemctl restart cloudwall

It then starts with the computer, and again by itself if it breaks down.
For a new version, unpack its archive and run install.sh there. The world and the settings stay.


SO THAT OTHERS CAN JOIN

Open UDP port 7777, both on the computer (sudo ufw allow 7777/udp) and at whoever hosts it. TCP is not needed.
Players type the address of the server in the first menu, and the password.


ADMINS

1. Join with your name and play for half a minute. From then on the name belongs to your computer.
2. Write it behind "admins =" in server.cfg.
3. Start the server again. The key left of 1 now opens the admin window in the game.


COPIES OF THE WORLD

The server makes one each hour and at each start. It keeps those of the last 24 hours, and one a day for 14 days.
Stop the server first, then, in its folder:

  ./start.sh --backups              lists them
  ./start.sh --go-back latest       goes back to the last one, or to one whose name begins with what you write

As a service:

  sudo systemctl stop cloudwall
  sudo -u cloudwall HOME=/opt/cloudwall/world /opt/cloudwall/start.sh --go-back latest
  sudo systemctl start cloudwall

Another version of the game can refuse to open the world. Then the server says so and leaves it as it is.


WHERE THINGS ARE

  world/mainland.db             the world. Copy it only while the server is stopped
  world/mainland-backups/       its copies
  world/mainland-problems/      what players sent about problems with the game

What the server says: journalctl -u cloudwall -f     The lines with [report] and [admin] are the ones to look at.
