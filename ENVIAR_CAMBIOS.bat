@echo off
title Enviando cambios a GitHub...
echo Seleccionando archivos...
git add .
set /p msg="prueba de scripts "
git commit -m "%msg%"
echo Subiendo a la nube...
git push origin master
echo.
echo ¡Listo! Ya puedes apagar la laptop.
pause